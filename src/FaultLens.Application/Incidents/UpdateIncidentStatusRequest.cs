using FaultLens.Domain.Enums;

namespace FaultLens.Application.Incidents;

public sealed record UpdateIncidentStatusRequest(IncidentStatus Status);