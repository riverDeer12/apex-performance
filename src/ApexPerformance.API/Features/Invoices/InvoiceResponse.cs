using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Features.Invoices;

public static class InvoiceStatuses
{
    public const string Created = nameof(Created);
    public const string Sent = nameof(Sent);
    public const string Paid = nameof(Paid);
    public const string Canceled = nameof(Canceled);

    public static string Of(Invoice invoice)
        => invoice.CanceledAt is not null ? Canceled
            : invoice.PaidAt is not null ? Paid
            : invoice.SentAt is not null ? Sent
            : Created;
}

public record InvoiceItemResponse(
    Guid Id,
    string Description,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount,
    Guid? MembershipProductId);

public record InvoiceResponse(
    Guid Id,
    string Number,
    string Plan,
    string Status,
    Guid? ClientId,
    string CustomerName,
    string CustomerEmail,
    string? CustomerAddress,
    DateTimeOffset IssuedAt,
    DateTimeOffset DueDate,
    string? Note,
    decimal Total,
    DateTimeOffset? SentAt,
    string? SentTo,
    DateTimeOffset? PaidAt,
    DateTimeOffset? CanceledAt,
    List<InvoiceItemResponse> Items)
{
    public static InvoiceResponse From(Invoice invoice) => new(
        invoice.Id,
        invoice.Number,
        invoice.Plan,
        InvoiceStatuses.Of(invoice),
        invoice.ClientId,
        invoice.CustomerName,
        invoice.CustomerEmail,
        invoice.CustomerAddress,
        invoice.IssuedAt,
        invoice.DueDate,
        invoice.Note,
        invoice.Total,
        invoice.SentAt,
        invoice.SentTo,
        invoice.PaidAt,
        invoice.CanceledAt,
        invoice.Items
            .OrderBy(x => x.Position)
            .Select(x => new InvoiceItemResponse(x.Id, x.Description, x.Quantity, x.UnitPrice, x.Amount,
                x.MembershipProductId))
            .ToList());
}
