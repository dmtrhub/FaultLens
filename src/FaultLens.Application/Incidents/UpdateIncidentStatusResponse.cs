using FaultLens.Domain.Enums;

namespace FaultLens.Application.Incidents;

public sealed record UpdateIncidentStatusResponse(
    Guid IncidentId,
    IncidentStatus Status,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt);