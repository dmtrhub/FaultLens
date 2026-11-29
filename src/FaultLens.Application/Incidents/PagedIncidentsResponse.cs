namespace FaultLens.Application.Incidents;

public sealed record PagedIncidentsResponse(
    IReadOnlyList<IncidentSummaryDto> Items,
    int Page,
    int PageSize,
    int TotalCount);