using FaultLens.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FaultLens.Infrastructure.Persistence.Configurations;

public sealed class LogEntryConfiguration : IEntityTypeConfiguration<LogEntry>
{
    public void Configure(EntityTypeBuilder<LogEntry> builder)
    {
        builder.ToTable("log_entries");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.ServiceName).HasMaxLength(200).IsRequired();
        builder.Property(entry => entry.Environment).HasMaxLength(100).IsRequired();
        builder.Property(entry => entry.Message).IsRequired();
        builder.Property(entry => entry.PayloadJson).HasColumnType("jsonb");
        builder.Property(entry => entry.FingerprintHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(entry => entry.FingerprintHash);
        builder.HasIndex(entry => new { entry.ServiceName, entry.Environment, entry.OccurredAt });
    }
}
