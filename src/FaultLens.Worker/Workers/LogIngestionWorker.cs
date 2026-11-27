using FaultLens.Application.Abstractions.AI;
using FaultLens.Application.Abstractions.Messaging;
using FaultLens.Domain.Entities;
using FaultLens.Domain.Enums;
using FaultLens.Infrastructure.Messaging;
using FaultLens.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Serilog.Context;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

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

        await channel.ExchangeDeclareAsync(
            exchange: _rabbitOptions.DeadLetterExchangeName,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: _rabbitOptions.DeadLetterQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: _rabbitOptions.DeadLetterQueueName,
            exchange: _rabbitOptions.DeadLetterExchangeName,
            routingKey: _rabbitOptions.DeadLetterRoutingKey,
            cancellationToken: stoppingToken);

        var queueArguments = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = _rabbitOptions.DeadLetterExchangeName,
            ["x-dead-letter-routing-key"] = _rabbitOptions.DeadLetterRoutingKey
        };

        await channel.QueueDeclareAsync(
            queue: _rabbitOptions.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArguments,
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
                    _logger.LogWarning(
                        "Received null log payload on queue {QueueName}; routing to DLQ.",
                        _rabbitOptions.QueueName);

                    await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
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
                var embeddingService = scope.ServiceProvider.GetRequiredService<ITextEmbeddingService>();
                var triageService = scope.ServiceProvider.GetRequiredService<IIncidentTriageService>();

                var now = DateTimeOffset.UtcNow;
                var mappedSeverity = MapSeverity(severity);

                var existingIncident = await dbContext.IncidentLogLinks
                    .Where(link =>
                        link.LogEntry.FingerprintHash == fingerprint &&
                        link.LogEntry.ServiceName == entry.ServiceName &&
                        link.LogEntry.Environment == entry.Environment &&
                        link.Incident.Status != IncidentStatus.Resolved)
                    .OrderByDescending(link => link.Incident.UpdatedAt)
                    .Select(link => link.Incident)
                    .FirstOrDefaultAsync(stoppingToken);

                Incident incident;
                var isNewIncident = false;

                if (existingIncident is not null)
                {
                    incident = existingIncident;
                    incident.LinkedLogCount += 1;
                    incident.UpdatedAt = now;

                    if (mappedSeverity > incident.Severity)
                    {
                        incident.Severity = mappedSeverity;
                    }
                }
                else
                {
                    isNewIncident = true;
                    incident = new Incident
                    {
                        Title = BuildIncidentTitle(entry.ServiceName, entry.Message),
                        Status = IncidentStatus.Open,
                        Severity = mappedSeverity,
                        ServiceName = entry.ServiceName,
                        Environment = entry.Environment,
                        LinkedLogCount = 1,
                        UpdatedAt = now
                    };

                    await EnrichIncidentAsync(
                        dbContext,
                        embeddingService,
                        triageService,
                        incident,
                        entry,
                        stoppingToken);

                    dbContext.Incidents.Add(incident);
                }

                var logLink = new IncidentLogLink
                {
                    Incident = incident,
                    LogEntry = entry
                };

                dbContext.LogEntries.Add(entry);
                dbContext.IncidentLogLinks.Add(logLink);

                await dbContext.SaveChangesAsync(stoppingToken);
                await channel.BasicAckAsync(deliveryTag, multiple: false, cancellationToken: stoppingToken);

                _logger.LogInformation(
                    "Persisted LogEntry {LogEntryId} and {Action} Incident {IncidentId} (LinkedLogCount={LinkedLogCount}) for {ServiceName} ({Environment})",
                    entry.Id,
                    isNewIncident ? "created" : "updated",
                    incident.Id,
                    incident.LinkedLogCount,
                    entry.ServiceName,
                    entry.Environment);
            }
            catch (JsonException ex)
            {
                _logger.LogError(
                    ex,
                    "Invalid JSON payload on DeliveryTag {DeliveryTag}; routing to DLQ.",
                    deliveryTag);

                await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            }
            catch (Exception ex)
            {
                var retryCount = GetRetryCount(eventArgs.BasicProperties?.Headers);

                if (retryCount < _rabbitOptions.MaxRetries)
                {
                    _logger.LogWarning(
                        ex,
                        "Transient failure processing DeliveryTag {DeliveryTag} (attempt {Attempt}/{MaxRetries}); requeueing.",
                        deliveryTag,
                        retryCount + 1,
                        _rabbitOptions.MaxRetries);

                    await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true, cancellationToken: stoppingToken);
                }
                else
                {
                    _logger.LogError(
                        ex,
                        "Exceeded max retries ({MaxRetries}) for DeliveryTag {DeliveryTag}; routing to DLQ.",
                        _rabbitOptions.MaxRetries,
                        deliveryTag);

                    await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
                }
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

    private static async Task EnrichIncidentAsync(
        ApplicationDbContext dbContext,
        ITextEmbeddingService embeddingService,
        IIncidentTriageService triageService,
        Incident incident,
        LogEntry entry,
        CancellationToken cancellationToken)
    {
        var latestDeployment = await dbContext.ReleaseDeployments
            .Where(d =>
                d.ServiceName == entry.ServiceName &&
                d.Environment == entry.Environment &&
                d.DeployedAt <= entry.OccurredAt)
            .OrderByDescending(d => d.DeployedAt)
            .FirstOrDefaultAsync(cancellationToken);

        RunbookEntry? matchedRunbook = null;
        var queryText = $"{entry.ServiceName} ({entry.Environment}): {entry.Message}";
        if (!string.IsNullOrWhiteSpace(entry.StackTrace))
        {
            var firstStackLines = string.Join('\n', entry.StackTrace.Split('\n').Take(6));
            queryText = $"{queryText}\n{firstStackLines}";
        }

        var embedding = await embeddingService.GenerateEmbeddingAsync(queryText, cancellationToken);
        if (embedding is { Length: > 0 })
        {
            var queryVector = new Vector(embedding);

            matchedRunbook = await dbContext.RunbookEntries
                .Where(r => r.Embedding != null)
                .OrderBy(r => r.Embedding!.CosineDistance(queryVector))
                .FirstOrDefaultAsync(cancellationToken);
        }

        var context = new IncidentTriageContext(
            IncidentId: incident.Id == Guid.Empty ? Guid.NewGuid() : incident.Id,
            Title: incident.Title,
            ServiceName: incident.ServiceName,
            Environment: incident.Environment,
            Severity: incident.Severity,
            LinkedLogCount: incident.LinkedLogCount,
            SampleMessage: entry.Message,
            SampleStackTrace: entry.StackTrace,
            OccurredAt: entry.OccurredAt,
            LatestDeploymentVersion: latestDeployment?.Version,
            LatestDeploymentCommitSha: latestDeployment?.CommitSha,
            LatestDeploymentAt: latestDeployment?.DeployedAt,
            MatchedRunbookTitle: matchedRunbook?.Title,
            MatchedRunbookResolution: matchedRunbook?.ResolutionSteps);

        var triageResult = await triageService.TriageAsync(context, cancellationToken);
        incident.TriageSummary = triageResult.TriageSummary;
        incident.RootCauseSummary = triageResult.RootCauseSummary;
    }

    private static string ComputeFingerprint(string serviceName, string environment, string message)
    {
        var normalizedMessage = NormalizeMessage(message);
        var normalized = $"{serviceName.Trim().ToLowerInvariant()}|{environment.Trim().ToLowerInvariant()}|{normalizedMessage}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string NormalizeMessage(string message)
    {
        var text = message.Trim().ToLowerInvariant();

        // 1. GUID-ovi -> <guid>
        text = Regex.Replace(
            text,
            @"\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b",
            "<guid>");

        // 2. Dugi hex stringovi (8+ karaktera, npr. commit sha, trace id) -> <hex>
        text = Regex.Replace(
            text,
            @"\b[0-9a-f]{8,}\b",
            "<hex>");

        // 3. Brojevi (npr. #9004, 123, portovi, ID-jevi) -> <num>
        text = Regex.Replace(
            text,
            @"#?\b\d+\b",
            "<num>");

        // 4. Višestruki razmaci -> jedan razmak
        text = Regex.Replace(text, @"\s+", " ");

        return text;
    }

    private static int GetRetryCount(IDictionary<string, object?>? headers)
    {
        if (headers is null ||
            !headers.TryGetValue("x-death", out var xDeathObj) ||
            xDeathObj is not IList<object> deaths ||
            deaths.Count == 0)
        {
            return 0;
        }

        if (deaths[0] is IDictionary<string, object?> firstDeath &&
            firstDeath.TryGetValue("count", out var countObj))
        {
            return countObj switch
            {
                long l => (int)l,
                int i => i,
                _ => 0
            };
        }

        return 0;
    }

    private static IncidentSeverity MapSeverity(LogSeverity severity) => severity switch
    {
        LogSeverity.Critical => IncidentSeverity.Critical,
        LogSeverity.Error => IncidentSeverity.High,
        LogSeverity.Warning => IncidentSeverity.Medium,
        _ => IncidentSeverity.Low
    };

    private static string BuildIncidentTitle(string serviceName, string message)
    {
        var cleanMessage = message.Trim();
        var firstLine = cleanMessage.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? cleanMessage;
        var title = $"{serviceName}: {firstLine}";
        return title.Length <= 300 ? title : title[..297] + "...";
    }
}