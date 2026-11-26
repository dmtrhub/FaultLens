using FaultLens.Application.Logs;

namespace FaultLens.Application.Abstractions.Messaging;

public sealed record LogIngestedMessage(
    Guid IngestionId,
    string CorrelationId,
    string ServiceName,
    string Environment,
    string Level,
    string Message,
    string? Exception,
    string? TraceId,
    DateTimeOffset OccurredAt);

public interface ILogMessagePublisher
{
    Task PublishAsync(LogIngestedMessage message, CancellationToken cancellationToken = default);
}