using FaultLens.Domain.Enums;

namespace FaultLens.Application.Incidents;

public sealed record ResolveIncidentResponse(
    Guid IncidentId,
    IncidentStatus Status,
    DateTimeOffset? ResolvedAt,
    Guid RunbookEntryId,
    bool EmbeddingGenerated);