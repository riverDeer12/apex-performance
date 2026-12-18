using ApexPerformance.API.Database.Entities.Abstract;

namespace ApexPerformance.API.Database.Entities;

/// <summary>
/// Daily price list of the webshop (shop.apex-performance.fit) exactly as it was
/// published, kept 30 days so it can be downloaded from the shop's "Cjenici" page.
/// </summary>
public class ShopPriceListFile : BaseEntity
{
    public required string FileName { get; set; }
    public required string Content { get; set; }
    public DateTimeOffset PublishedAt { get; set; }

    // Why it was published: daily schedule, price change in the administration or by hand.
    public required string Reason { get; set; }

    // Prices by product id, for the lowest price in the last 30 days
    // and to tell whether prices changed since the last file.
    public required string PricesJson { get; set; }
}
