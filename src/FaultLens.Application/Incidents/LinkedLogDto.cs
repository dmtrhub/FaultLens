using FaultLens.Domain.Enums;

namespace FaultLens.Application.Incidents;

public sealed record LinkedLogDto(
    Guid Id,
    LogSeverity Severity,
    string Message,
    string? StackTrace,
    DateTimeOffset OccurredAt);