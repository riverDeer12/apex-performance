using ApexPerformance.API.Database.Entities.Abstract;

namespace ApexPerformance.API.Database.Entities;

/// <summary>
/// Pro forma invoice (predračun) for Private Coaching, Online Coaching or a Membership product.
/// It is not fiscalized: the fiscalized invoice is issued in the fiscal program after the payment.
/// Customer data is copied when it is created, so it stays as it was sent.
/// </summary>
public class Invoice : BaseEntity
{
    // Shown on the document, e.g. "12/1/1": sequence number / business premise / device.
    public required string Number { get; set; }

    // Sequence number starts from 1 every year.
    public int Year { get; set; }
    public int SequenceNumber { get; set; }

    /// <summary>
    /// One of <see cref="Constants.ClientPlans"/>.
    /// </summary>
    public required string Plan { get; set; }

    // Empty for a future online Membership purchase by someone who isn't a client yet.
    public Guid? ClientId { get; set; }
    public Client? Client { get; set; }

    public required string CustomerName { get; set; }
    public required string CustomerEmail { get; set; }
    public string? CustomerAddress { get; set; }

    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset DueDate { get; set; }

    public string? Note { get; set; }

    public decimal Total { get; set; }

    // Last time it was sent to the customer by e-mail.
    public DateTimeOffset? SentAt { get; set; }
    public string? SentTo { get; set; }

    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }

    public ICollection<InvoiceItem> Items { get; set; } = [];
}

public class InvoiceItem
{
    public Guid Id { get; set; }

    public Guid InvoiceId { get; set; }
    public Invoice Invoice { get; set; } = null!;

    // Order of the items on the document.
    public int Position { get; set; }

    public required string Description { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }

    // Membership product the item was made from.
    public Guid? MembershipProductId { get; set; }
    public MembershipProduct? MembershipProduct { get; set; }
}
