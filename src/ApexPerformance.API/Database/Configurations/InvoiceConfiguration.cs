using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApexPerformance.API.Database.Configurations;

public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Number).HasMaxLength(50);
        builder.Property(e => e.Plan).HasMaxLength(50);
        builder.Property(e => e.CustomerName).HasMaxLength(200);
        builder.Property(e => e.CustomerEmail).HasMaxLength(200);
        builder.Property(e => e.CustomerAddress).HasMaxLength(500);
        builder.Property(e => e.Note).HasMaxLength(1000);
        builder.Property(e => e.SentTo).HasMaxLength(200);
        builder.Property(e => e.Total).HasPrecision(10, 2);

        // Numbers are never given twice in a year, canceled invoices keep theirs.
        // The number itself repeats every year ("1/1/1"), so it is not unique.
        builder.HasIndex(e => new { e.Year, e.SequenceNumber }).IsUnique();

        builder.HasOne(e => e.Client)
            .WithMany()
            .HasForeignKey(e => e.ClientId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(e => e.Items)
            .WithOne(e => e.Invoice)
            .HasForeignKey(e => e.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable("Invoices");
    }
}

public class InvoiceItemConfiguration : IEntityTypeConfiguration<InvoiceItem>
{
    public void Configure(EntityTypeBuilder<InvoiceItem> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Description).HasMaxLength(500);
        builder.Property(e => e.Quantity).HasPrecision(10, 2);
        builder.Property(e => e.UnitPrice).HasPrecision(10, 2);
        builder.Property(e => e.Amount).HasPrecision(10, 2);

        builder.HasOne(e => e.MembershipProduct)
            .WithMany()
            .HasForeignKey(e => e.MembershipProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.ToTable("InvoiceItems");
    }
}

public class MembershipProductConfiguration : IEntityTypeConfiguration<MembershipProduct>
{
    public void Configure(EntityTypeBuilder<MembershipProduct> builder)
    {
        builder.HasKey(e => e.Id);

        builder.HasQueryFilter(x => !x.IsDeleted);

        builder.Property(e => e.Name).HasMaxLength(200);
        builder.Property(e => e.Description).HasMaxLength(2000);
        builder.Property(e => e.Price).HasPrecision(10, 2);

        builder.ToTable("MembershipProducts");
    }
}
