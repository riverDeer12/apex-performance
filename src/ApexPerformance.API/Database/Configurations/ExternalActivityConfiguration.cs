using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApexPerformance.API.Database.Configurations;

public class ExternalActivityConfiguration : IEntityTypeConfiguration<ExternalActivity>
{
    public void Configure(EntityTypeBuilder<ExternalActivity> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.Source).HasMaxLength(32);
        builder.Property(e => e.SourceApp).HasMaxLength(100);
        builder.Property(e => e.ExternalId).HasMaxLength(200);
        builder.Property(e => e.ActivityType).HasMaxLength(32);

        // Clients are soft deleted: a deleted client's activities stay but are left out.
        builder.HasOne(e => e.Client)
            .WithMany()
            .HasForeignKey(e => e.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(e => !e.Client.IsDeleted);

        // The phone sends the same workout again (reinstall, lost anchor): one row per workout.
        builder.HasIndex(e => new { e.ClientId, e.Source, e.ExternalId }).IsUnique();
        builder.HasIndex(e => new { e.ClientId, e.StartedAt });

        builder.ToTable("ExternalActivities");
    }
}
