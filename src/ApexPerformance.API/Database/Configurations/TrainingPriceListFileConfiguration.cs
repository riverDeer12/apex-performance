using ApexPerformance.API.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ApexPerformance.API.Database.Configurations;

public class TrainingPriceListFileConfiguration : IEntityTypeConfiguration<TrainingPriceListFile>
{
    public void Configure(EntityTypeBuilder<TrainingPriceListFile> builder)
    {
        builder.HasKey(e => e.Id);

        builder.Property(e => e.FileName).HasMaxLength(200);
        builder.Property(e => e.Reason).HasMaxLength(50);

        builder.HasIndex(e => e.FileName).IsUnique();
        builder.HasIndex(e => e.PublishedAt);

        builder.ToTable("TrainingPriceListFiles");
    }
}
