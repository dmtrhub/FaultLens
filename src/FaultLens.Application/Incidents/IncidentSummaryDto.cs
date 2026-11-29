using FaultLens.Domain.Enums;

namespace FaultLens.Application.Incidents;

public sealed record IncidentSummaryDto(
    Guid Id,
    string Title,
    string ServiceName,
    string Environment,
    IncidentSeverity Severity,
    IncidentStatus Status,
    int LinkedLogCount,
    string? TriageSummary,
    string? RootCauseSummary,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ResolvedAt);