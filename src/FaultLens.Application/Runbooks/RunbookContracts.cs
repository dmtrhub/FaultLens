namespace FaultLens.Application.Runbooks;

public sealed record RunbookSearchMatchDto(
    Guid Id,
    string Title,
    string Symptoms,
    string ResolutionSteps,
    double CosineDistance,
    DateTimeOffset CreatedAt);

public sealed record RunbookSearchResponse(
    string Query,
    IReadOnlyList<RunbookSearchMatchDto> Matches);