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
/// <para>
/// The appointment's clients (and those with a request on it) are locked with it, after it and
/// before the transaction: their credits are then changed by one request at a time, also by flows of
/// other appointments. Flows that change credits without an appointment (creating appointments,
/// generating the schedule) lock only the clients (<see cref="BeginForClientsAsync"/>). Locks are
/// always taken appointment first, then clients in order of their id, so two requests never wait on
/// each other.
/// </para>
/// </summary>
public sealed class AppointmentLock : IAsyncDisposable
{
    private readonly ApexPerformanceContext _context;
    private readonly List<string> _locked = [];
    private bool _connectionOpened;
    private IDbContextTransaction? _transaction;

    private AppointmentLock(ApexPerformanceContext context)
    {
        _context = context;
    }

    public static async Task<AppointmentLock> BeginAsync(ApexPerformanceContext context, Guid appointmentId,
        CancellationToken cancellationToken)
    {
        return await BeginAsync(context, async appointmentLock =>
        {
            await appointmentLock.LockAsync($"appointment-{appointmentId}", cancellationToken);

            // Read under the appointment's lock: its clients and requests change only under it.
            var clientIds = await context.ClientAppointments
                .Where(x => x.AppointmentId == appointmentId)
                .Select(x => x.ClientId)
                .Union(context.AppointmentRequests
                    .Where(x => x.AppointmentId == appointmentId)
                    .Select(x => x.ClientId))
                .ToListAsync(cancellationToken);

            await appointmentLock.LockClientsAsync(clientIds, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Only the clients, for changing their credits outside an appointment's lock.</summary>
    public static async Task<AppointmentLock> BeginForClientsAsync(ApexPerformanceContext context,
        IEnumerable<Guid> clientIds, CancellationToken cancellationToken)
    {
        return await BeginAsync(context,
            appointmentLock => appointmentLock.LockClientsAsync(clientIds, cancellationToken), cancellationToken);
    }

    private static async Task<AppointmentLock> BeginAsync(ApexPerformanceContext context,
        Func<AppointmentLock, Task> takeLocks, CancellationToken cancellationToken)
    {
        var appointmentLock = new AppointmentLock(context);

        if (!context.Database.IsRelational())
            return appointmentLock;

        try
        {
            // The locks belong to the session, so the connection stays the same until they are released.
            await context.Database.OpenConnectionAsync(cancellationToken);
            appointmentLock._connectionOpened = true;

            if (context.Database.IsSqlServer())
                await takeLocks(appointmentLock);

            appointmentLock._transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        }
        catch
        {
            await appointmentLock.DisposeAsync();
            throw;
        }

        return appointmentLock;
    }

    private async Task LockClientsAsync(IEnumerable<Guid> clientIds, CancellationToken cancellationToken)
    {
        foreach (var clientId in clientIds.Distinct().Order())
            await LockAsync($"client-{clientId}", cancellationToken);
    }

    private async Task LockAsync(string resource, CancellationToken cancellationToken)
    {
        // sp_getapplock returns a negative code (timeout, deadlock) instead of failing: never go on without the lock.
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             DECLARE @result int;
             EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = N'Exclusive',
                 @LockOwner = N'Session', @LockTimeout = 15000;
             IF @result < 0 THROW 51000, N'The appointment is being changed by another request.', 1;
             """,
            cancellationToken);
        _locked.Add(resource);
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null)
            await _transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Rolls back what was not committed, then releases the locks.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        for (var i = _locked.Count - 1; i >= 0; i--)
        {
            var resource = _locked[i];

            try
            {
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"EXEC sp_releaseapplock @Resource = {resource}, @LockOwner = N'Session'");
            }
            catch
            {
                // A broken connection ends the session, and the locks with it: the pooled connection
                // is not reused with a lock still held.
                SqlConnectionPools.Clear(_context);
                break;
            }
        }

        _locked.Clear();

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
