using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FaultLens.Application.Abstractions.Messaging;
using FaultLens.Domain.Entities;
using FaultLens.Domain.Enums;
using FaultLens.Infrastructure.Messaging;
using FaultLens.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Serilog.Context;

namespace FaultLens.Worker.Workers;

public sealed class LogIngestionWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqOptions _rabbitOptions;
    private readonly ILogger<LogIngestionWorker> _logger;

    public LogIngestionWorker(
        IServiceScopeFactory scopeFactory,
        IOptions<RabbitMqOptions> rabbitOptions,
        ILogger<LogIngestionWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _rabbitOptions = rabbitOptions.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _rabbitOptions.HostName,
            Port = _rabbitOptions.Port,
            UserName = _rabbitOptions.UserName,
            Password = _rabbitOptions.Password,
            VirtualHost = _rabbitOptions.VirtualHost
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: _rabbitOptions.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 16, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
        {
            var deliveryTag = eventArgs.DeliveryTag;

            try
            {
                var json = Encoding.UTF8.GetString(eventArgs.Body.Span);
                var payload = JsonSerializer.Deserialize<LogIngestedMessage>(json);

                if (payload is null)
                {
                    _logger.LogWarning("Received malformed log payload on queue {QueueName}; acknowledging to discard.", _rabbitOptions.QueueName);
                    await channel.BasicAckAsync(deliveryTag, multiple: false, cancellationToken: stoppingToken);
                    return;
                }

                using var correlationScope = LogContext.PushProperty("CorrelationId", payload.CorrelationId);

                var severity = Enum.TryParse<LogSeverity>(payload.Level, ignoreCase: true, out var parsed)
                    ? parsed
                    : LogSeverity.Error;

                var fingerprint = ComputeFingerprint(payload.ServiceName, payload.Environment, payload.Message);

                var entry = new LogEntry
                {
                    ServiceName = payload.ServiceName,
                    Environment = payload.Environment,
                    Severity = severity,
                    Message = payload.Message,
                    StackTrace = payload.Exception,
                    PayloadJson = payload.TraceId is not null
                        ? JsonSerializer.Serialize(new { payload.TraceId, payload.IngestionId })
                        : JsonSerializer.Serialize(new { payload.IngestionId }),
                    FingerprintHash = fingerprint,
                    OccurredAt = payload.OccurredAt
                };

                using var scope = _scopeFactory.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

                dbContext.LogEntries.Add(entry);
                await dbContext.SaveChangesAsync(stoppingToken);

                await channel.BasicAckAsync(deliveryTag, multiple: false, cancellationToken: stoppingToken);

                _logger.LogInformation(
                    "Persisted LogEntry {LogEntryId} for {ServiceName} ({Environment})",
                    entry.Id,
                    entry.ServiceName,
                    entry.Environment);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process log message with DeliveryTag {DeliveryTag}.", deliveryTag);
                await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, cancellationToken: stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: _rabbitOptions.QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation("LogIngestionWorker listening on queue {QueueName}.", _rabbitOptions.QueueName);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private static string ComputeFingerprint(string serviceName, string environment, string message)
    {
        var normalized = $"{serviceName.Trim().ToLowerInvariant()}|{environment.Trim().ToLowerInvariant()}|{message.Trim()}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}