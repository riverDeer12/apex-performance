using ApexPerformance.API.Features.PriceLists;
using ApexPerformance.API.Services.Implementation;
using Hangfire;

namespace ApexPerformance.API.BackgroundJobs;

/// <summary>
/// Publishes the price list of the training packages every day at 7:30 and sends an
/// alert at 7:45 when it is still missing. At start-up a new file is published when the
/// prices in TrainingPriceListService differ from the last file (prices change with a deploy).
/// </summary>
public class TrainingPriceListJob
{
    private const string PublishJobId = "apex-training-price-list";
    private const string PublishSchedule = "30 7 * * *";
    private const string CheckJobId = "apex-training-price-list-check";
    private const string CheckSchedule = "45 7 * * *";

    // Webshop price list jobs that were scheduled on 18.12.2026 and removed the same day.
    private static readonly string[] RemovedJobIds = ["apex-shop-price-list", "apex-shop-price-list-check"];

    private readonly TrainingPriceListService _service;

    public TrainingPriceListJob(TrainingPriceListService service)
    {
        _service = service;
    }

    public static void Schedule()
    {
        foreach (var jobId in RemovedJobIds)
            RecurringJob.RemoveIfExists(jobId);

        var options = new RecurringJobOptions { TimeZone = PriceListService.GetCroatianTimeZone() };

        RecurringJob.AddOrUpdate<TrainingPriceListJob>(PublishJobId, job => job.Publish(), PublishSchedule, options);
        RecurringJob.AddOrUpdate<TrainingPriceListJob>(CheckJobId, job => job.Check(), CheckSchedule, options);

        BackgroundJob.Enqueue<TrainingPriceListService>(service => service.PublishIfPricesChangedAsync());
    }

    [AutomaticRetry(Attempts = 3, DelaysInSeconds = new[] { 60, 120, 180 })]
    public async Task Publish()
        => await _service.PublishAsync(PriceListPublishReasons.Scheduled);

    [AutomaticRetry(Attempts = 0)]
    public async Task Check()
        => await _service.AlertIfNotPublishedTodayAsync();
}
