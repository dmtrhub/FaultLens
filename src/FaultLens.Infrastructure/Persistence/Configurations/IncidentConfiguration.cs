using FaultLens.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FaultLens.Infrastructure.Persistence.Configurations;

public sealed class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> builder)
    {
        builder.ToTable("incidents");
        builder.HasKey(incident => incident.Id);
        builder.Property(incident => incident.Title).HasMaxLength(300).IsRequired();
        builder.Property(incident => incident.ServiceName).HasMaxLength(200).IsRequired();
        builder.Property(incident => incident.Environment).HasMaxLength(100).IsRequired();
        builder.HasIndex(incident => new { incident.Status, incident.ServiceName, incident.Environment });
    }
}
