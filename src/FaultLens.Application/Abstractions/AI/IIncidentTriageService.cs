namespace FaultLens.Application.Abstractions.AI;

public interface IIncidentTriageService
{
    Task<IncidentTriageResult> TriageAsync(
        IncidentTriageContext context,
        CancellationToken cancellationToken = default);
}