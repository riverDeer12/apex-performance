using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Shop;

/// <summary>
/// Pieces held by checkouts that are still being paid. A pending order holds its pieces for as
/// long as its Stripe link can still be paid, so two customers can't buy the last piece at once:
/// the shop and the checkout count the stock minus what is held. Paying turns the hold into a
/// sale (ShopOrderService.ConfirmAsync lowers the stock); an expired, abandoned or cancelled
/// checkout releases it, because only Pending orders hold anything.
/// </summary>
internal static class ShopReservations
{
    // The Stripe link lasts an hour (ShopCheckoutEndpoint.CheckoutValidFor), plus a few minutes for a
    // payment finishing at the last moment. Older pending orders can no longer be paid.
    public static readonly TimeSpan HeldFor = TimeSpan.FromMinutes(70);

    /// <summary>Pieces of each variant held by pending checkouts at <paramref name="now"/>.</summary>
    public static async Task<Dictionary<Guid, int>> HeldAsync(ApexPerformanceContext context,
        IReadOnlyCollection<Guid>? variantIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now - HeldFor;

        var items = context.ShopOrderItems
            .AsNoTracking()
            .Where(x => x.Order.Status == ShopOrderStatuses.Pending && x.Order.CreatedAt > since);

        if (variantIds is not null)
            items = items.Where(x => variantIds.Contains(x.VariantId));

        return await items
            .GroupBy(x => x.VariantId)
            .Select(x => new { VariantId = x.Key, Quantity = x.Sum(i => i.Quantity) })
            .ToDictionaryAsync(x => x.VariantId, x => x.Quantity, cancellationToken);
    }

    /// <summary>Pieces a new customer can still buy.</summary>
    public static int Available(int stock, IReadOnlyDictionary<Guid, int> held, Guid variantId)
        => Math.Max(0, stock - held.GetValueOrDefault(variantId));

    /// <summary>
    /// Lets one checkout at a time count and hold the stock, until the transaction ends. Checkouts
    /// are few, so waiting a moment for another one is fine. Only SQL Server has the lock.
    /// </summary>
    public static async Task LockAsync(ApexPerformanceContext context, CancellationToken cancellationToken)
    {
        if (!context.Database.IsSqlServer())
            return;

        await context.Database.ExecuteSqlRawAsync(
            "EXEC sp_getapplock @Resource = N'shop-checkout', @LockMode = N'Exclusive', " +
            "@LockOwner = N'Transaction', @LockTimeout = 15000", cancellationToken);
    }
}
