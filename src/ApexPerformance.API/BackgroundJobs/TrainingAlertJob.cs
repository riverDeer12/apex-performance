using System.Net;
using System.Text;
using ApexPerformance.API.Database;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using Hangfire;

namespace ApexPerformance.API.BackgroundJobs;

/// <summary>
/// Every evening at 22:30 (Croatian time) emails the trainings of the day that may have been
/// saved by mistake (TrainingAlerts), nothing when there are none. Only reports: nothing is
/// changed. Runs everywhere except development and test by default, "TrainingAlerts:Enabled"
/// turns it on or off and "TrainingAlerts:Email" changes the recipient. Administrators see the
/// same list for any day at GET api/training-alerts.
/// </summary>
public class TrainingAlertJob
{
    private const string JobId = "training-alerts";
    private const string Schedule = "30 22 * * *";
    private const string DefaultEmail = "info@rdd.software";

    private readonly ApexPerformanceContext _context;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;
    private readonly IEmailService _emailService;
    private readonly ILogger<TrainingAlertJob> _logger;

    public TrainingAlertJob(ApexPerformanceContext context, IConfiguration configuration,
        IWebHostEnvironment environment, IEmailService emailService, ILogger<TrainingAlertJob> logger)
    {
        _context = context;
        _configuration = configuration;
        _environment = environment;
        _emailService = emailService;
        _logger = logger;
    }

    public static void ScheduleJob(IWebHostEnvironment environment, IConfiguration configuration)
    {
        var enabled = configuration.GetValue<bool?>("TrainingAlerts:Enabled") ??
                      !(environment.IsDevelopment() || environment.IsEnvironment("Test"));

        if (enabled)
            RecurringJob.AddOrUpdate<TrainingAlertJob>(JobId, job => job.Run(CancellationToken.None), Schedule,
                new RecurringJobOptions { TimeZone = PriceListService.GetCroatianTimeZone() });
        else
            RecurringJob.RemoveIfExists(JobId);
    }

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    public async Task Run(CancellationToken cancellationToken)
    {
        var timeZone = PriceListService.GetCroatianTimeZone();
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).DateTime);

        var alerts = await TrainingAlertsQuery.FindAsync(_context, day, timeZone, cancellationToken);

        if (alerts.Count == 0)
            return;

        var to = _configuration["TrainingAlerts:Email"] ?? DefaultEmail;
        var site = _configuration["WebAppUrl"] ?? _environment.EnvironmentName;
        var subject = $"Apex Performance: {alerts.Count} {(alerts.Count == 1 ? "sumnjiv trening" : "sumnjivih treninga")} " +
                      $"{day:dd.MM.yyyy.} ({site})";

        _emailService.SendErrorAlertEmail(to, subject, BuildHtml(subject, alerts, timeZone));

        _logger.LogInformation("Sent alert about {Count} trainings of {Day} to {Email}.", alerts.Count, day, to);
    }

    public static string BuildHtml(string subject, IEnumerable<TrainingAlerts.Alert> alerts, TimeZoneInfo timeZone)
    {
        string Encode(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
        string Time(DateTimeOffset? value) => value is { } time
            ? TimeZoneInfo.ConvertTime(time, timeZone).ToString("HH:mm")
            : "–";

        var rows = new StringBuilder();

        foreach (var alert in alerts)
        {
            var x = alert.Training;
            var status = x.IsCompleted ? "završen" : x.StartedAt is not null ? "u tijeku" : "planiran";

            rows.Append(
                "<tr>" +
                $"<td style=\"padding:8px;border-bottom:1px solid #ddd;vertical-align:top\"><b>{Encode(x.ClientName)}</b><br>{Encode(x.Name)}</td>" +
                $"<td style=\"padding:8px;border-bottom:1px solid #ddd;vertical-align:top;white-space:nowrap\">{Time(x.StartedAt)}–{Time(x.EndedAt)}<br><small>{status}</small></td>" +
                $"<td style=\"padding:8px;border-bottom:1px solid #ddd;vertical-align:top\">{Encode(x.CreatorName)}<br><small>spremljeno {Time(x.CreatedAt)}</small></td>" +
                $"<td style=\"padding:8px;border-bottom:1px solid #ddd;vertical-align:top\">{Encode(string.Join("; ", alert.Reasons.Select(TrainingAlerts.Describe)))}" +
                $"<br><small style=\"color:#777\">{x.Id}</small></td>" +
                "</tr>");
        }

        return
            "<div style=\"font-family:Segoe UI,Arial,sans-serif;color:#222;max-width:900px\">" +
            $"<h2 style=\"margin-bottom:4px\">{Encode(subject)}</h2>" +
            "<p>Ovi treninzi su možda spremljeni greškom. Ništa nije promijenjeno: provjeri s trenerom, " +
            "a lažan trening obriši na webu ili u aplikaciji (tako se ponovno izračunaju osobni rekordi).</p>" +
            "<table cellpadding=\"0\" cellspacing=\"0\" width=\"100%\" style=\"border-collapse:collapse\">" +
            "<tr><th align=\"left\" style=\"padding:8px\">Klijent / trening</th><th align=\"left\" style=\"padding:8px\">Vrijeme</th>" +
            "<th align=\"left\" style=\"padding:8px\">Spremio</th><th align=\"left\" style=\"padding:8px\">Zašto</th></tr>" +
            $"{rows}</table>" +
            "</div>";
    }
}
