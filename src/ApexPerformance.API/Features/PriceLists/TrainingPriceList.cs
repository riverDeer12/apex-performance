using System.Text;
using System.Text.Json;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.PriceLists;

/// <summary>
/// Package of trainings with its price and anchor price ("bazna cijena"). Individual and
/// online coaching packages cost the same (cooperation rules 1.2).
/// </summary>
public record TrainingPackage(string Code, string Name, int Trainings, decimal Price, decimal? AnchorPrice);

public record TrainingPackagesResponse(string AnchorPriceDate, List<TrainingPackage> Packages);

public record TrainingPriceListFileResponse(string FileName, DateTimeOffset PublishedAt, string Reason, string Url);

/// <summary>
/// Price list of the training packages shown on apex-performance.fit, with current, lowest
/// (last 30 days) and anchor prices, in the same CSV format as the ReViv Plus price list.
/// Prices are set here, so they change with a deploy: the daily publish at 7:30 and a check
/// at start-up publish a new file when they differ from the last one.
/// </summary>
public class TrainingPriceListService
{
    public const int RetentionDays = 30;
    public const string Brand = "Apex Performance";
    public const string UnitOfMeasure = "trening";
    public const string Category = "Personalni treninzi";

    // Change a price here; the anchor price stays the price on the anchor date.
    public static readonly IReadOnlyList<TrainingPackage> Packages =
    [
        new("APX-PT-08", "Paket 8 treninga", 8, 280m, 280m),
        new("APX-PT-10", "Paket 10 treninga", 10, 320m, 320m),
        new("APX-PT-12", "Paket 12 treninga", 12, 360m, 360m),
    ];

    private const string DefaultFileNamePrefix = "CJENIK_USLUGA_APEX_PERFORMANCE_VISKOVO";
    // Pravilnik o isticanju bazne cijene (NN 132/2026, from 17.11.2026.): for services and goods other than
    // food, drinks, cosmetics and household goods the base price is the price on 10.9.2026.
    private const string DefaultAnchorDate = "10.9.2026.";

    private readonly ApexPerformanceContext _context;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;
    private readonly ILogger<TrainingPriceListService> _logger;

    public TrainingPriceListService(ApexPerformanceContext context, IConfiguration configuration,
        IEmailService emailService, ILogger<TrainingPriceListService> logger)
    {
        _context = context;
        _configuration = configuration;
        _emailService = emailService;
        _logger = logger;
    }

    public string AnchorDate => _configuration["PriceList:Trainings:AnchorDate"] ?? DefaultAnchorDate;

    private string FileNamePrefix => _configuration["PriceList:Trainings:FileNamePrefix"] ?? DefaultFileNamePrefix;

    // Alerts go only to the developer, never by default to the studio.
    private string? AlertEmail => _configuration["PriceList:Trainings:AlertEmail"];

    public static Dictionary<string, decimal> CurrentPrices() => Packages.ToDictionary(x => x.Code, x => x.Price);

    public static PriceListRow ToRow(TrainingPackage package, decimal lowestPrice)
        => new(package.Name, package.Code, Brand, package.Trainings, UnitOfMeasure, package.Price, null,
            lowestPrice, package.AnchorPrice, null, Category);

    public async Task<TrainingPriceListFile> PublishAsync(string reason)
    {
        var now = DateTimeOffset.UtcNow;
        var localNow = TimeZoneInfo.ConvertTime(now, PriceListService.GetCroatianTimeZone());

        var current = CurrentPrices();
        var lowest = LowestPrices(current, await PublishedPricesAsync(now.AddDays(-RetentionDays)));

        var fileName = PriceListCsv.BuildFileName(FileNamePrefix, localNow);

        // Two publishes in the same minute share the file name, the later one wins.
        var file = await _context.TrainingPriceListFiles.FirstOrDefaultAsync(x => x.FileName == fileName);

        if (file is null)
        {
            file = new TrainingPriceListFile { FileName = fileName, Content = "", Reason = reason, PricesJson = "" };
            _context.TrainingPriceListFiles.Add(file);
        }

        file.Content = PriceListCsv.Build(Packages.Select(x => ToRow(x, lowest[x.Code])), AnchorDate);
        file.PublishedAt = now;
        file.Reason = reason;
        file.PricesJson = JsonSerializer.Serialize(current);

        var expired = await _context.TrainingPriceListFiles
            .Where(x => x.PublishedAt < now.AddDays(-RetentionDays))
            .ToListAsync();
        _context.TrainingPriceListFiles.RemoveRange(expired);

        await _context.SaveChangesAsync();

        _logger.LogInformation("Published training price list {FileName} ({Reason}).", fileName, reason);

        return file;
    }

    /// <summary>
    /// Publishes a new file when a package, its price, its anchor price or the anchor date
    /// differs from the last file (or there is none yet). Runs at start-up, so a deploy
    /// with new prices publishes them.
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 120)]
    public async Task PublishIfPricesChangedAsync()
    {
        var lastFile = await _context.TrainingPriceListFiles
            .OrderByDescending(x => x.PublishedAt)
            .FirstOrDefaultAsync();

        if (lastFile is null || PricesDiffer(CurrentPrices(), ReadPrices(lastFile.PricesJson)) ||
            !lastFile.Content.StartsWith(Header()) || AnchorPricesDiffer(lastFile.Content))
            await PublishAsync(PriceListPublishReasons.PriceChange);
    }

    // First line of the file, it names the anchor date.
    private string Header() => PriceListCsv.Build([], AnchorDate);

    // Rows of the last file without the lowest price, which depends on earlier files.
    public static bool AnchorPricesDiffer(string content)
    {
        var rows = content.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(x => x.Split(';'))
            .Where(x => x.Length >= 10)
            .ToDictionary(x => x[1], x => x[9]);

        return Packages.Any(x => !rows.TryGetValue(x.Code, out var anchor) ||
                                 anchor != (x.AnchorPrice is null ? "" : PriceListCsv.FormatPrice(x.AnchorPrice.Value)));
    }

    public static bool PricesDiffer(IReadOnlyDictionary<string, decimal> current,
        IReadOnlyDictionary<string, decimal> last)
        => current.Count != last.Count ||
           current.Any(x => !last.TryGetValue(x.Key, out var price) || price != x.Value);

    public async Task AlertIfNotPublishedTodayAsync()
    {
        var timeZone = PriceListService.GetCroatianTimeZone();
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).Date;
        var startOfToday = new DateTimeOffset(today, timeZone.GetUtcOffset(today));

        if (await _context.TrainingPriceListFiles.AnyAsync(x => x.PublishedAt >= startOfToday))
            return;

        _logger.LogError("Training price list was not published today.");

        if (string.IsNullOrEmpty(AlertEmail))
            return;

        _emailService.SendTrainingPriceListAlertEmail(AlertEmail,
            $"Cjenik treninga za apex-performance.fit nije objavljen danas ({today:d.M.yyyy.}). " +
            "Provjerite Hangfire posao \"apex-training-price-list\" i ručno objavite cjenik " +
            "(POST api/price-lists/trainings/publish).");
    }

    // Lowest price by package code: the current price or a lower one from a recent file.
    public static Dictionary<string, decimal> LowestPrices(IDictionary<string, decimal> current,
        IEnumerable<Dictionary<string, decimal>> published)
    {
        var lowest = new Dictionary<string, decimal>(current);

        foreach (var prices in published)
        foreach (var (code, price) in prices)
        {
            if (lowest.TryGetValue(code, out var value) && price < value)
                lowest[code] = price;
        }

        return lowest;
    }

    private async Task<List<Dictionary<string, decimal>>> PublishedPricesAsync(DateTimeOffset from)
        => (await _context.TrainingPriceListFiles
                .Where(x => x.PublishedAt >= from)
                .Select(x => x.PricesJson)
                .ToListAsync())
            .Select(ReadPrices)
            .ToList();

    private static Dictionary<string, decimal> ReadPrices(string pricesJson)
        => string.IsNullOrEmpty(pricesJson)
            ? new()
            : JsonSerializer.Deserialize<Dictionary<string, decimal>>(pricesJson) ?? new();
}

internal static class TrainingPriceListUrls
{
    public static TrainingPriceListFileResponse ToResponse(HttpContext http, string fileName,
        DateTimeOffset publishedAt, string reason)
        => new(fileName, publishedAt, reason,
            $"{http.Request.Scheme}://{http.Request.Host}/api/price-lists/trainings/files/{Uri.EscapeDataString(fileName)}");
}

/// <summary>
/// Training packages with their prices and anchor prices, shown on the landing page.
/// </summary>
public class GetTrainingPackagesEndpoint : EndpointWithoutRequest<TrainingPackagesResponse>
{
    private readonly TrainingPriceListService _service;

    public GetTrainingPackagesEndpoint(TrainingPriceListService service)
    {
        _service = service;
    }

    public override void Configure()
    {
        Get("api/price-lists/trainings/packages");
        AllowAnonymous();
        Options(x => x.WithTags("PriceLists"));
    }

    public override Task HandleAsync(CancellationToken cancellationToken)
        => SendAsync(new TrainingPackagesResponse(_service.AnchorDate, TrainingPriceListService.Packages.ToList()),
            cancellation: cancellationToken);
}

/// <summary>
/// Price lists of the training packages from the last 30 days, newest first.
/// </summary>
public class GetTrainingPriceListsEndpoint : EndpointWithoutRequest<List<TrainingPriceListFileResponse>>
{
    private readonly ApexPerformanceContext _context;

    public GetTrainingPriceListsEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("api/price-lists/trainings");
        AllowAnonymous();
        Options(x => x.WithTags("PriceLists"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var from = DateTimeOffset.UtcNow.AddDays(-TrainingPriceListService.RetentionDays);

        var files = await _context.TrainingPriceListFiles
            .AsNoTracking()
            .Where(x => x.PublishedAt >= from)
            .OrderByDescending(x => x.PublishedAt)
            .Select(x => new { x.FileName, x.PublishedAt, x.Reason })
            .ToListAsync(cancellationToken);

        await SendAsync(files
                .Select(x => TrainingPriceListUrls.ToResponse(HttpContext, x.FileName, x.PublishedAt, x.Reason))
                .ToList(),
            cancellation: cancellationToken);
    }
}

/// <summary>
/// Price list file exactly as it was published (CSV, UTF-8 with BOM for Excel).
/// </summary>
public class DownloadTrainingPriceListEndpoint : EndpointWithoutRequest
{
    private readonly ApexPerformanceContext _context;

    public DownloadTrainingPriceListEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("api/price-lists/trainings/files/{fileName}");
        AllowAnonymous();
        Options(x => x.WithTags("PriceLists"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var fileName = Route<string>("fileName", isRequired: true);

        var file = await _context.TrainingPriceListFiles
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.FileName == fileName, cancellationToken);

        if (file is null)
        {
            await SendNotFoundAsync(cancellationToken);
            return;
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(file.Content)).ToArray();

        await SendBytesAsync(bytes, file.FileName, "text/csv; charset=utf-8", cancellation: cancellationToken);
    }
}

/// <summary>
/// Publishes the training price list right away, e.g. when the scheduled publish failed.
/// </summary>
public class PublishTrainingPriceListEndpoint : EndpointWithoutRequest<TrainingPriceListFileResponse>
{
    private readonly TrainingPriceListService _service;

    public PublishTrainingPriceListEndpoint(TrainingPriceListService service)
    {
        _service = service;
    }

    public override void Configure()
    {
        Post("api/price-lists/trainings/publish");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator);
        Options(x => x.WithTags("PriceLists"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var file = await _service.PublishAsync(PriceListPublishReasons.Manual);

        await SendAsync(TrainingPriceListUrls.ToResponse(HttpContext, file.FileName, file.PublishedAt, file.Reason),
            cancellation: cancellationToken);
    }
}
