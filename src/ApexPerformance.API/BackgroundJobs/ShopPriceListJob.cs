using ApexPerformance.API.Features.Shop;
using ApexPerformance.API.Services.Implementation;
using Hangfire;

namespace ApexPerformance.API.BackgroundJobs;

/// <summary>
/// The webshop (shop.apex-performance.fit) must publish its price list every day by 8:00.
/// It is published at 7:30, and at 7:45 an alert email is sent if it is still missing,
/// so there is time to publish it by hand. Price changes in the administration publish
/// a new file during the day as well (ShopPriceListService.PublishIfChangedLater).
/// </summary>
public class ShopPriceListJob
{
    private const string PublishJobId = "apex-shop-price-list";
    private const string PublishSchedule = "30 7 * * *";
    private const string CheckJobId = "apex-shop-price-list-check";
    private const string CheckSchedule = "45 7 * * *";

    private readonly ShopPriceListService _service;

    public ShopPriceListJob(ShopPriceListService service)
    {
        _service = service;
    }

    public static void Schedule()
    {
        var options = new RecurringJobOptions { TimeZone = PriceListService.GetCroatianTimeZone() };

        RecurringJob.AddOrUpdate<ShopPriceListJob>(PublishJobId, job => job.Publish(), PublishSchedule, options);
        RecurringJob.AddOrUpdate<ShopPriceListJob>(CheckJobId, job => job.Check(), CheckSchedule, options);
    }

    [AutomaticRetry(Attempts = 3, DelaysInSeconds = new[] { 60, 120, 180 })]
    public async Task Publish()
        => await _service.PublishAsync(PriceListPublishReasons.Scheduled);

    [AutomaticRetry(Attempts = 0)]
    public async Task Check()
        => await _service.AlertIfNotPublishedTodayAsync();
}
