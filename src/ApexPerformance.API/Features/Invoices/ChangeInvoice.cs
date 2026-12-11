using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;

namespace ApexPerformance.API.Features.Invoices;

/// <summary>
/// Sends the invoice as a PDF to the client's e-mail. It can be sent again
/// (e.g. after the client lost it), but not when it is canceled.
/// </summary>
public class SendInvoiceEndpoint : EndpointWithoutRequest<InvoiceResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;

    public SendInvoiceEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IConfiguration configuration, IEmailService emailService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _configuration = configuration;
        _emailService = emailService;
    }

    public override void Configure()
    {
        Post("api/invoices/{id}/send");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Invoices"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var invoice = await InvoiceAccess.FindVisible(_context, _currentUserService,
            Route<Guid>("id", isRequired: true), cancellationToken);

        if (invoice is null)
            ThrowError(ErrorCodes.NotFound);

        if (invoice.CanceledAt is not null)
            ThrowError(ErrorCodes.AlreadyChanged);

        var settings = InvoiceSettings.From(_configuration);
        var pdf = InvoicePdf.Generate(invoice, settings);

        try
        {
            _emailService.SendInvoiceEmail(invoice, settings, pdf, InvoicePdf.FileName(invoice));
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Sending invoice {Number} failed", invoice.Number);
            ThrowError(ErrorCodes.ErrorSendingEmail);
        }

        invoice.SentAt = DateTimeOffset.UtcNow;
        invoice.SentTo = invoice.CustomerEmail;

        await _context.SaveChangesAsync(cancellationToken);

        await SendAsync(InvoiceResponse.From(invoice), cancellation: cancellationToken);
    }
}

/// <summary>
/// Marks the invoice as paid; the fiscalized invoice is then issued in the fiscal program.
/// </summary>
public class MarkInvoicePaidEndpoint : EndpointWithoutRequest<InvoiceResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public MarkInvoicePaidEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Post("api/invoices/{id}/paid");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Invoices"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var invoice = await InvoiceAccess.FindVisible(_context, _currentUserService,
            Route<Guid>("id", isRequired: true), cancellationToken);

        if (invoice is null)
            ThrowError(ErrorCodes.NotFound);

        if (invoice.CanceledAt is not null || invoice.PaidAt is not null)
            ThrowError(ErrorCodes.AlreadyChanged);

        invoice.PaidAt = DateTimeOffset.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        await SendAsync(InvoiceResponse.From(invoice), cancellation: cancellationToken);
    }
}

/// <summary>
/// Cancels an unpaid invoice. It keeps its number, numbers are never reused.
/// </summary>
public class CancelInvoiceEndpoint : EndpointWithoutRequest<InvoiceResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;

    public CancelInvoiceEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService)
    {
        _context = context;
        _currentUserService = currentUserService;
    }

    public override void Configure()
    {
        Post("api/invoices/{id}/cancel");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Invoices"));
    }

    public override async Task HandleAsync(CancellationToken cancellationToken)
    {
        var invoice = await InvoiceAccess.FindVisible(_context, _currentUserService,
            Route<Guid>("id", isRequired: true), cancellationToken);

        if (invoice is null)
            ThrowError(ErrorCodes.NotFound);

        if (invoice.CanceledAt is not null || invoice.PaidAt is not null)
            ThrowError(ErrorCodes.AlreadyChanged);

        invoice.CanceledAt = DateTimeOffset.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        await SendAsync(InvoiceResponse.From(invoice), cancellation: cancellationToken);
    }
}
