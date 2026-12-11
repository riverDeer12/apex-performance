using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Trainings;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Features.Invoices;

public record CreateInvoiceItemRequest(
    // For Membership, the item is the product: its name and price are used.
    Guid? MembershipProductId,
    string? Description,
    decimal Quantity,
    decimal? UnitPrice);

public record CreateInvoiceRequest(
    Guid ClientId,
    // Client's plan when empty.
    string? Plan,
    string? CustomerAddress,
    string? Note,
    // Days until the due date, the configured default when empty.
    int? DueDays,
    List<CreateInvoiceItemRequest> Items);

/// <summary>
/// Staff create a pro forma invoice for a client; a coach only for their own clients.
/// It is sent to the client separately (see <see cref="SendInvoiceEndpoint"/>).
/// </summary>
public class CreateInvoiceEndpoint : Endpoint<CreateInvoiceRequest, InvoiceResponse>
{
    private readonly ApexPerformanceContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IConfiguration _configuration;

    public CreateInvoiceEndpoint(ApexPerformanceContext context, ICurrentUserService currentUserService,
        IConfiguration configuration)
    {
        _context = context;
        _currentUserService = currentUserService;
        _configuration = configuration;
    }

    public override void Configure()
    {
        Post("api/invoices");
        Roles(UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach);
        Options(x => x.WithTags("Invoices"));
    }

    public override async Task HandleAsync(CreateInvoiceRequest request, CancellationToken cancellationToken)
    {
        var client = await _context.Clients.FirstOrDefaultAsync(x => x.Id == request.ClientId, cancellationToken);

        if (client is null ||
            !await TrainingAccess.CanManageClient(_context, _currentUserService, client.Id, cancellationToken))
            ThrowError(ErrorCodes.NotFound);

        var plan = string.IsNullOrWhiteSpace(request.Plan) ? client.Plan : request.Plan;

        if (!ClientPlans.All.Contains(plan))
            ThrowError(x => x.Plan, ErrorCodes.NotValid);

        var productIds = request.Items
            .Where(x => x.MembershipProductId is not null)
            .Select(x => x.MembershipProductId!.Value)
            .Distinct()
            .ToList();

        var products = await _context.MembershipProducts
            .Where(x => productIds.Contains(x.Id) && x.IsActive)
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var items = new List<InvoiceItem>();

        foreach (var item in request.Items)
        {
            // Membership is sold as prepared products, coaching by items the staff write.
            if ((plan == ClientPlans.Membership) != (item.MembershipProductId is not null))
                ThrowError(x => x.Items, ErrorCodes.NotValid);

            MembershipProduct? product = null;

            if (item.MembershipProductId is { } productId && !products.TryGetValue(productId, out product))
                ThrowError(x => x.Items, ErrorCodes.NotFound);

            var description = product?.Name ?? item.Description!.Trim();
            var unitPrice = product?.Price ?? item.UnitPrice!.Value;

            items.Add(new InvoiceItem
            {
                Position = items.Count,
                Description = description,
                Quantity = item.Quantity,
                UnitPrice = unitPrice,
                Amount = Math.Round(item.Quantity * unitPrice, 2, MidpointRounding.AwayFromZero),
                MembershipProductId = product?.Id
            });
        }

        var settings = InvoiceSettings.From(_configuration);
        var issuedAt = DateTimeOffset.UtcNow;
        var year = InvoiceNumbering.YearOf(issuedAt);

        var invoice = new Invoice
        {
            Number = "",
            Year = year,
            Plan = plan,
            Client = client,
            CustomerName = client.FullName,
            CustomerEmail = client.Email,
            CustomerAddress = Clean(request.CustomerAddress),
            IssuedAt = issuedAt,
            DueDate = issuedAt.AddDays(request.DueDays ?? settings.DueDays),
            Note = Clean(request.Note),
            Total = items.Sum(x => x.Amount),
            Items = items
        };

        _context.Invoices.Add(invoice);

        // Two invoices created at the same time could take the same number:
        // the unique index refuses the second one, which then takes the next.
        for (var attempt = 1;; attempt++)
        {
            invoice.SequenceNumber = await InvoiceNumbering.NextSequenceNumber(_context, year, cancellationToken);
            invoice.Number = InvoiceNumbering.Format(invoice.SequenceNumber, settings);

            try
            {
                await _context.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
            }
        }

        await SendAsync(InvoiceResponse.From(invoice), cancellation: cancellationToken);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class CreateInvoiceValidator : Validator<CreateInvoiceRequest>
{
    public CreateInvoiceValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Plan).Must(x => x is null || ClientPlans.All.Contains(x)).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.CustomerAddress).MaximumLength(500).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Note).MaximumLength(1000).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.DueDays).InclusiveBetween(0, 365).WithMessage(ErrorCodes.NotValid);
        RuleFor(x => x.Items).NotEmpty().WithMessage(ErrorCodes.Required);
        RuleFor(x => x.Items.Count).LessThanOrEqualTo(50).WithMessage(ErrorCodes.NotValid)
            .When(x => x.Items is not null);

        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(x => x.Quantity).GreaterThan(0).LessThanOrEqualTo(1000).WithMessage(ErrorCodes.NotValid);

            item.When(x => x.MembershipProductId is null, () =>
            {
                item.RuleFor(x => x.Description).NotEmpty().WithMessage(ErrorCodes.Required);
                item.RuleFor(x => x.Description).MaximumLength(500).WithMessage(ErrorCodes.NotValid);
                item.RuleFor(x => x.UnitPrice).NotNull().WithMessage(ErrorCodes.Required);
                item.RuleFor(x => x.UnitPrice).InclusiveBetween(0, 100_000).WithMessage(ErrorCodes.NotValid);
            });
        });
    }
}
