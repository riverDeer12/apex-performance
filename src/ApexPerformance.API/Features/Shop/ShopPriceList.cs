using System.Text;
using System.Text.Json;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.PriceLists;
using ApexPerformance.API.Services.Implementation;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Shop;

/// <summary>
/// Daily price list of the webshop (shop.apex-performance.fit) with current, lowest
/// (last 30 days) and anchor prices, required for shops selling to consumers. Same CSV
/// format as the ReViv Plus price list (PriceListCsv). Prices are the ones set in the
/// administration; a price change publishes a new file during the day.
/// </summary>
public class ShopPriceListService
{
    public const int RetentionDays = 30;

    // Trtni 21, Viškovo, internet shop 1, storage 01.
    private const string DefaultFileNamePrefix = "INTERNET_TRGOVINA_TRTNI21_VISKOVO_W1_01";
    private const string DefaultAnchorDate = "2.5.2025.";
    public const string DefaultBrand = "Apex Performance";
    public const string UnitOfMeasure = "kom";

    private readonly ApexPerformanceContext _context;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;
    private readonly ILogger<ShopPriceListService> _logger;

    public ShopPriceListService(ApexPerformanceContext context, IConfiguration configuration,
        IEmailService emailService, ILogger<ShopPriceListService> logger)
    {
        _context = context;
        _configuration = configuration;
        _emailService = emailService;
        _logger = logger;
    }

    // Shown to customers next to the anchor price, e.g. "2.5.2025.".
    public string AnchorDate => _configuration["PriceList:ApexPerformance:AnchorDate"] ?? DefaultAnchorDate;

    private string FileNamePrefix =>
        _configuration["PriceList:ApexPerformance:FileNamePrefix"] ?? DefaultFileNamePrefix;

    // Alerts go only to the developer, never by default to the shop owner.
    private string? AlertEmail => _configuration["PriceList:ApexPerformance:AlertEmail"];

    private IQueryable<ShopProduct> Listed()
        => ShopCatalog.Visible(_context).OrderBy(x => x.SortOrder).ThenBy(x => x.Name);

    public static string CodeOf(ShopProduct product)
        => string.IsNullOrWhiteSpace(product.Code) ? product.Slug.ToUpperInvariant() : product.Code;

    public static PriceListRow ToRow(ShopProduct product, decimal lowestPrice)
        => new(product.Name, CodeOf(product),
            string.IsNullOrWhiteSpace(product.Brand) ? DefaultBrand : product.Brand,
            1, UnitOfMeasure, product.Price, null, lowestPrice, product.AnchorPrice, product.Barcode,
            product.Category);

    public async Task<ShopPriceListFile> PublishAsync(string reason)
    {
        var products = await Listed().ToListAsync();

        var now = DateTimeOffset.UtcNow;
        var localNow = TimeZoneInfo.ConvertTime(now, PriceListService.GetCroatianTimeZone());

        var currentPrices = products.ToDictionary(x => x.Id, x => x.Price);
        var lowestPrices = await GetLowestPricesLast30DaysAsync(currentPrices);

        var fileName = PriceListCsv.BuildFileName(FileNamePrefix, localNow);

        // Two publishes in the same minute share the file name, the later one wins.
        var file = await _context.ShopPriceListFiles.FirstOrDefaultAsync(x => x.FileName == fileName);

        if (file is null)
        {
            file = new ShopPriceListFile { FileName = fileName, Content = "", Reason = reason, PricesJson = "" };
            _context.ShopPriceListFiles.Add(file);
        }

        file.Content = PriceListCsv.Build(products.Select(x => ToRow(x, lowestPrices[x.Id])), AnchorDate);
        file.PublishedAt = now;
        file.Reason = reason;
        file.PricesJson = JsonSerializer.Serialize(currentPrices);

        var expired = await _context.ShopPriceListFiles
            .Where(x => x.PublishedAt < now.AddDays(-RetentionDays))
            .ToListAsync();
        _context.ShopPriceListFiles.RemoveRange(expired);

        await _context.SaveChangesAsync();

        _logger.LogInformation("Published shop price list {FileName} ({Reason}).", fileName, reason);

        return file;
    }

    /// <summary>
    /// Publishes a new file only when a product was added, removed or got another price
    /// since the last file. Called after products are saved in the administration.
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 120)]
    public async Task PublishIfPricesChangedAsync()
    {
        var current = await Listed().Select(x => new { x.Id, x.Price }).ToListAsync();

        var lastFile = await _context.ShopPriceListFiles
            .OrderByDescending(x => x.PublishedAt)
            .FirstOrDefaultAsync();

        var last = lastFile is null ? new Dictionary<Guid, decimal>() : ReadPrices(lastFile.PricesJson);

        if (PricesDiffer(current.ToDictionary(x => x.Id, x => x.Price), last))
            await PublishAsync(PriceListPublishReasons.PriceChange);
    }

    public static bool PricesDiffer(IReadOnlyDictionary<Guid, decimal> current, IReadOnlyDictionary<Guid, decimal> last)
        => current.Count != last.Count ||
           current.Any(x => !last.TryGetValue(x.Key, out var price) || price != x.Value);

    public async Task AlertIfNotPublishedTodayAsync()
    {
        var timeZone = PriceListService.GetCroatianTimeZone();
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, timeZone).Date;
        var startOfToday = new DateTimeOffset(today, timeZone.GetUtcOffset(today));

        if (await _context.ShopPriceListFiles.AnyAsync(x => x.PublishedAt >= startOfToday))
            return;

        _logger.LogError("Shop price list was not published today.");

        if (string.IsNullOrEmpty(AlertEmail))
            return;

        _emailService.SendShopPriceListAlertEmail(AlertEmail,
            $"Cjenik za shop.apex-performance.fit nije objavljen danas ({today:d.M.yyyy.}). " +
            "Objava je obavezna do 8:00. Provjerite Hangfire posao \"apex-shop-price-list\" " +
            "i ručno objavite cjenik (Webshop → Proizvodi → Objavi cjenik).");
    }

    /// <summary>
    /// Lowest price by product id: the lowest of the current prices and the prices
    /// in files published in the last 30 days.
    /// </summary>
    public async Task<Dictionary<Guid, decimal>> GetLowestPricesLast30DaysAsync(
        IDictionary<Guid, decimal> currentPrices, CancellationToken cancellationToken = default)
    {
        var from = DateTimeOffset.UtcNow.AddDays(-RetentionDays);

        var recent = await _context.ShopPriceListFiles
            .Where(x => x.PublishedAt >= from)
            .Select(x => x.PricesJson)
            .ToListAsync(cancellationToken);

        return LowestPrices(currentPrices, recent.Select(ReadPrices));
    }

    public static Dictionary<Guid, decimal> LowestPrices(IDictionary<Guid, decimal> currentPrices,
        IEnumerable<Dictionary<Guid, decimal>> publishedPrices)
    {
        var lowest = new Dictionary<Guid, decimal>(currentPrices);

        foreach (var prices in publishedPrices)
        foreach (var (productId, price) in prices)
        {
            if (lowest.TryGetValue(productId, out var current) && price < current)
                lowest[productId] = price;
        }

        return lowest;
    }

    private static Dictionary<Guid, decimal> ReadPrices(string pricesJson)
        => string.IsNullOrEmpty(pricesJson)
            ? new()
            : JsonSerializer.Deserialize<Dictionary<Guid, decimal>>(pricesJson) ?? new();

    // After products are saved: the job compares prices with the last file.
    public static void PublishIfChangedLater()
        => BackgroundJob.Enqueue<ShopPriceListService>(service => service.PublishIfPricesChangedAsync());
}

public record ShopPriceListFileResponse(string FileName, DateTimeOffset PublishedAt, string Reason, string Url);

internal static class ShopPriceListUrls
{
    public static ShopPriceListFileResponse ToResponse(HttpContext http, string fileName, DateTimeOffset publishedAt,
        string reason)
        => new(fileName, publishedAt, reason,
            $"{http.Request.Scheme}://{http.Request.Host}/api/shop/price-lists/files/{Uri.EscapeDataString(fileName)}");
}

/// <summary>
/// Price lists of the last 30 days, newest first, for the shop's "Cjenici" page.
/// </summary>
public class GetShopPriceListsEndpoint : EndpointWithoutRequest<List<ShopPriceListFileResponse>>
{
    private readonly ApexPerformanceContext _context;

    public GetShopPriceListsEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("api/shop/price-lists");
        AllowAnonymous();
        Options(x => x.WithTags("Shop"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var from = DateTimeOffset.UtcNow.AddDays(-ShopPriceListService.RetentionDays);

        var files = await _context.ShopPriceListFiles
            .AsNoTracking()
            .Where(x => x.PublishedAt >= from)
            .OrderByDescending(x => x.PublishedAt)
            .Select(x => new { x.FileName, x.PublishedAt, x.Reason })
            .ToListAsync(cancellationToken);

        await SendAsync(files
                .Select(x => ShopPriceListUrls.ToResponse(HttpContext, x.FileName, x.PublishedAt, x.Reason))
                .ToList(),
            cancellation: cancellationToken);
    }
}

/// <summary>
/// Price list file exactly as it was published (CSV, UTF-8 with BOM for Excel).
/// </summary>
public class DownloadShopPriceListEndpoint : EndpointWithoutRequest
{
    private readonly ApexPerformanceContext _context;

    public DownloadShopPriceListEndpoint(ApexPerformanceContext context)
    {
        _context = context;
    }

    public override void Configure()
    {
        Get("api/shop/price-lists/files/{fileName}");
        AllowAnonymous();
        Options(x => x.WithTags("Shop"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var fileName = Route<string>("fileName", isRequired: true);

        var file = await _context.ShopPriceListFiles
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
/// Publishes the price list right away, e.g. after setting up anchor prices
/// or when the scheduled publish failed.
/// </summary>
public class PublishShopPriceListEndpoint : EndpointWithoutRequest<ShopPriceListFileResponse>
{
    private readonly ShopPriceListService _service;

    public PublishShopPriceListEndpoint(ShopPriceListService service)
    {
        _service = service;
    }

    public override void Configure()
    {
        Post("api/shop/admin/price-lists/publish");
        Roles(ShopAdmin.Roles);
        Options(x => x.WithTags("Shop"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var file = await _service.PublishAsync(PriceListPublishReasons.Manual);

        await SendAsync(ShopPriceListUrls.ToResponse(HttpContext, file.FileName, file.PublishedAt, file.Reason),
            cancellation: cancellationToken);
    }
}
