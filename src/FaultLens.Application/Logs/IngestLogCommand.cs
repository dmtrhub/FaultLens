namespace FaultLens.Application.Logs;

public sealed record IngestLogCommand(
    string ServiceName,
    string Environment,
    string Level,
    string Message,
    string? Exception = null,
    string? TraceId = null,
    DateTimeOffset? Timestamp = null);

public sealed record IngestLogResponse(
    Guid IngestionId,
    string CorrelationId,
    string Status);