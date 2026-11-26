using FaultLens.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FaultLens.Infrastructure.Persistence.Configurations;

public sealed class ReleaseDeploymentConfiguration : IEntityTypeConfiguration<ReleaseDeployment>
{
    public void Configure(EntityTypeBuilder<ReleaseDeployment> builder)
    {
        builder.ToTable("release_deployments");
        builder.HasKey(deployment => deployment.Id);
        builder.Property(deployment => deployment.ServiceName).HasMaxLength(200).IsRequired();
        builder.Property(deployment => deployment.Environment).HasMaxLength(100).IsRequired();
        builder.Property(deployment => deployment.Version).HasMaxLength(100).IsRequired();
        builder.Property(deployment => deployment.CommitSha).HasMaxLength(64);
        builder.HasIndex(deployment => new { deployment.ServiceName, deployment.Environment, deployment.DeployedAt });
    }
}
