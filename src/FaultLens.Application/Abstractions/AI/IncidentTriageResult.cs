namespace FaultLens.Application.Abstractions.AI;

public sealed record IncidentTriageResult(
    string TriageSummary,
    string RootCauseSummary);