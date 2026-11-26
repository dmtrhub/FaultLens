using FaultLens.Domain.Common;
using FaultLens.Domain.Enums;

namespace FaultLens.Domain.Entities;

public sealed class Incident : BaseEntity
{
    public Incident()
    {
    }

    public required string Title { get; set; }
    public IncidentStatus Status { get; set; } = IncidentStatus.Open;
    public IncidentSeverity Severity { get; set; }
    public required string ServiceName { get; set; }
    public required string Environment { get; set; }
    public int LinkedLogCount { get; set; }
    public string? RootCauseSummary { get; set; }
    public string? TriageSummary { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }

    public ICollection<IncidentLogLink> LogLinks { get; set; } = [];
}
