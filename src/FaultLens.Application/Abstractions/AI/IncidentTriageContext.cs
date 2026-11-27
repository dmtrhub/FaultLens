using FaultLens.Domain.Enums;

namespace FaultLens.Application.Abstractions.AI;

public sealed record IncidentTriageContext(
    Guid IncidentId,
    string Title,
    string ServiceName,
    string Environment,
    IncidentSeverity Severity,
    int LinkedLogCount,
    string SampleMessage,
    string? SampleStackTrace,
    DateTimeOffset OccurredAt,
    string? LatestDeploymentVersion,
    string? LatestDeploymentCommitSha,
    DateTimeOffset? LatestDeploymentAt,
    string? MatchedRunbookTitle,
    string? MatchedRunbookResolution);