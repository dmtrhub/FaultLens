using FaultLens.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FaultLens.Infrastructure.Persistence.Configurations;

public sealed class IncidentLogLinkConfiguration : IEntityTypeConfiguration<IncidentLogLink>
{
    public void Configure(EntityTypeBuilder<IncidentLogLink> builder)
    {
        builder.ToTable("incident_log_links");
        builder.HasKey(link => link.Id);

        builder.HasOne(link => link.Incident)
            .WithMany(incident => incident.LogLinks)
            .HasForeignKey(link => link.IncidentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(link => link.LogEntry)
            .WithMany()
            .HasForeignKey(link => link.LogEntryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(link => new { link.IncidentId, link.LogEntryId }).IsUnique();
    }
}
