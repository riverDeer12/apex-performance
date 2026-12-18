using ApexPerformance.API.Database.Entities.Abstract;

namespace ApexPerformance.API.Database.Entities;

/// <summary>
/// Price list of the training packages (apex-performance.fit) exactly as it was published,
/// kept 30 days so it can be downloaded from the "Cjenici" page.
/// </summary>
public class TrainingPriceListFile : BaseEntity
{
    public required string FileName { get; set; }
    public required string Content { get; set; }
    public DateTimeOffset PublishedAt { get; set; }

    // Why it was published: daily schedule, price change or by hand.
    public required string Reason { get; set; }

    // Prices by package code, for the lowest price in the last 30 days
    // and to tell whether prices changed since the last file.
    public required string PricesJson { get; set; }
}
