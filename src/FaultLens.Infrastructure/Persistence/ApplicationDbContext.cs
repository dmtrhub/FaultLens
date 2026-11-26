using FaultLens.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FaultLens.Infrastructure.Persistence;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    public DbSet<LogEntry> LogEntries => Set<LogEntry>();
    public DbSet<Incident> Incidents => Set<Incident>();
    public DbSet<IncidentLogLink> IncidentLogLinks => Set<IncidentLogLink>();
    public DbSet<ReleaseDeployment> ReleaseDeployments => Set<ReleaseDeployment>();
    public DbSet<RunbookEntry> RunbookEntries => Set<RunbookEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}
