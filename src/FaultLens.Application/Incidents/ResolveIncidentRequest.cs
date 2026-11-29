namespace FaultLens.Application.Incidents;

public sealed record ResolveIncidentRequest(
    string Title,
    string ResolutionSummary,
    string? RootCauseConfirmed,
    string? Symptoms);