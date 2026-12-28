using ApexPerformance.API.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ApexPerformance.API.Utilities;

/// <summary>
/// One change of an appointment's status (with what it does to credits) at a time. Cancelling,
/// declining and approving a cancelation request each read the status, save the new one and give
/// the credits back; two of them at once both read "Approved" and both gave the credits back.
/// Each of them begins this transaction first and only then reads the appointment, so the second
/// waits until the first has committed and then sees the new status. Everything up to the commit
/// is one transaction: an error halfway leaves nothing changed. Like
/// <see cref="Features.Shop.ShopReservations.LockAsync"/>, the lock is a SQL Server application
/// lock held by the transaction, here per appointment; other databases (tests) get no
/// transaction and no lock.
/// </summary>
public static class AppointmentLock
{
    public static async Task<IDbContextTransaction?> BeginAsync(ApexPerformanceContext context, Guid appointmentId,
        CancellationToken cancellationToken)
    {
        if (!context.Database.IsRelational())
            return null;

        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        if (context.Database.IsSqlServer())
        {
            var resource = $"appointment-{appointmentId}";

            // sp_getapplock returns a negative code (timeout, deadlock) instead of failing: never go on without the lock.
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 DECLARE @result int;
                 EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = N'Exclusive',
                     @LockOwner = N'Transaction', @LockTimeout = 15000;
                 IF @result < 0 THROW 51000, N'The appointment is being changed by another request.', 1;
                 """,
                cancellationToken);
        }

        return transaction;
    }
}
