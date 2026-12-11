using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Invoices;

/// <summary>
/// Invoices the logged staff member may see, newest first; optionally of one client or plan.
/// </summary>
public class GetInvoicesEndpoint : EndpointWithoutRequest<List<InvoiceResponse>>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetInvoicesEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Get("api/invoices");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Invoices"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var clientId = Query<Guid?>("clientId", isRequired: false);
        var plan = Query<string?>("plan", isRequired: false);

        var invoices = await InvoiceAccess.GetVisibleInvoices(_context, _currentUserService, cancellationToken);

        if (clientId is not null)
            invoices = invoices.Where(x => x.ClientId == clientId);

        if (!string.IsNullOrWhiteSpace(plan))
            invoices = invoices.Where(x => x.Plan == plan);

        var list = await invoices
            .Include(x => x.Items)
            .OrderByDescending(x => x.IssuedAt)
            .Take(500)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        await SendAsync(list.Select(InvoiceResponse.From).ToList(), cancellation: cancellationToken);
    }
}

public class GetInvoiceEndpoint : EndpointWithoutRequest<InvoiceResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public GetInvoiceEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Get("api/invoices/{id}");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Invoices"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var invoice = await InvoiceAccess.FindVisible(_context, _currentUserService,
            Route<Guid>("id", isRequired: true), cancellationToken);

        if (invoice is null)
            ThrowError(ErrorCodes.NotFound);

        await SendAsync(InvoiceResponse.From(invoice), cancellation: cancellationToken);
    }
}

/// <summary>
/// The invoice as a PDF, the same one that is sent to the client.
/// </summary>
public class DownloadInvoicePdfEndpoint : EndpointWithoutRequest
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IConfiguration _configuration;

    public DownloadInvoicePdfEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IConfiguration configuration)
    {
        _context = context;
        _currentUserService = currentUserService;
        _configuration = configuration;
    }

    public override void Configure()
    {
        Get("api/invoices/{id}/pdf");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Invoices"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var invoice = await InvoiceAccess.FindVisible(_context, _currentUserService,
            Route<Guid>("id", isRequired: true), cancellationToken);

        if (invoice is null)
            ThrowError(ErrorCodes.NotFound);

        var pdf = InvoicePdf.Generate(invoice, InvoiceSettings.From(_configuration));

        await SendBytesAsync(pdf, InvoicePdf.FileName(invoice), "application/pdf",
            cancellation: cancellationToken);
    }
}
