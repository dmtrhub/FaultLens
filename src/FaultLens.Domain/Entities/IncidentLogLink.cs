using FaultLens.Domain.Common;

namespace FaultLens.Domain.Entities;

public sealed class IncidentLogLink : BaseEntity
{
    public IncidentLogLink()
    {
    }

    public Guid IncidentId { get; set; }
    public Incident Incident { get; set; } = null!;

    public Guid LogEntryId { get; set; }
    public LogEntry LogEntry { get; set; } = null!;
}
