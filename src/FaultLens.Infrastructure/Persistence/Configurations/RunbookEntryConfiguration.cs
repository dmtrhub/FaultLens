using FaultLens.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FaultLens.Infrastructure.Persistence.Configurations;

public sealed class RunbookEntryConfiguration : IEntityTypeConfiguration<RunbookEntry>
{
    public void Configure(EntityTypeBuilder<RunbookEntry> builder)
    {
        builder.ToTable("runbook_entries");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Title).HasMaxLength(300).IsRequired();
        builder.Property(entry => entry.Symptoms).IsRequired();
        builder.Property(entry => entry.ResolutionSteps).IsRequired();
        builder.Property(entry => entry.Embedding).HasColumnType("vector(768)");
        builder.HasIndex(entry => entry.Title);
    }
}
 