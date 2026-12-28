using ApexPerformance.API.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ApexPerformance.API.Utilities;

/// <summary>
/// One change of an appointment's status (with what it does to credits) at a time. Cancelling,
/// declining, approving, starting and answering a cancelation request each read the status, save the
/// new one and change credits; two of them at once both decided on the same old status (both gave
/// the credits back, or a start put "InProgress" back over "Canceled"). Each of them begins with this
/// and only then reads the appointment, so the second waits until the first has committed and then
/// sees the new status. Everything up to <see cref="CommitAsync"/> is one transaction: an error
/// halfway leaves nothing changed.
/// <para>
/// The lock is a SQL Server application lock per appointment, held by the session and taken before
/// the transaction begins, then released after it ended. Appointments and Clients are system-versioned
/// (temporal) tables: SQL Server refuses to change a row in a transaction that began before another
/// transaction changed that row, so a transaction begun before waiting for the lock could not save
/// the appointment the first request had just changed. Other databases (tests) get no transaction
/// and no lock.
/// </para>
/// </summary>
public sealed class AppointmentLock : IAsyncDisposable
{
    private readonly ApexPerformanceContext _context;
    private readonly string _resource;
    private bool _connectionOpened;
    private bool _locked;
    private IDbContextTransaction? _transaction;

    private AppointmentLock(ApexPerformanceContext context, Guid appointmentId)
    {
        _context = context;
        _resource = $"appointment-{appointmentId}";
    }

    public static async Task<AppointmentLock> BeginAsync(ApexPerformanceContext context, Guid appointmentId,
        CancellationToken cancellationToken)
    {
        var appointmentLock = new AppointmentLock(context, appointmentId);

        if (!context.Database.IsRelational())
            return appointmentLock;

        try
        {
            // The lock belongs to the session, so the connection stays the same until it is released.
            await context.Database.OpenConnectionAsync(cancellationToken);
            appointmentLock._connectionOpened = true;

            if (context.Database.IsSqlServer())
            {
                // sp_getapplock returns a negative code (timeout, deadlock) instead of failing: never go on without the lock.
                await context.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                     DECLARE @result int;
                     EXEC @result = sp_getapplock @Resource = {appointmentLock._resource}, @LockMode = N'Exclusive',
                         @LockOwner = N'Session', @LockTimeout = 15000;
                     IF @result < 0 THROW 51000, N'The appointment is being changed by another request.', 1;
                     """,
                    cancellationToken);
                appointmentLock._locked = true;
            }

            appointmentLock._transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        }
        catch
        {
            await appointmentLock.DisposeAsync();
            throw;
        }

        return appointmentLock;
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null)
            await _transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Rolls back what was not committed, then releases the lock.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        if (_locked)
        {
            _locked = false;

            try
            {
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC sp_releaseapplock @Resource = {_resource}, @LockOwner = N'Session'");
            }
            catch
            {
                // A broken connection ends the session, and the lock with it: the pooled connection
                // is not reused with the lock still held.
                SqlConnectionPools.Clear(_context);
            }
        }

        if (_connectionOpened)
        {
            _connectionOpened = false;
            await _context.Database.CloseConnectionAsync();
        }
    }

    private static class SqlConnectionPools
    {
        public static void Clear(ApexPerformanceContext context)
        {
            if (context.Database.GetDbConnection() is Microsoft.Data.SqlClient.SqlConnection connection)
                Microsoft.Data.SqlClient.SqlConnection.ClearPool(connection);
        }
    }
}
