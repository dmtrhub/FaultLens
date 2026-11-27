namespace FaultLens.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; init; } = "localhost";
    public int Port { get; init; } = 5672;
    public string UserName { get; init; } = "guest";
    public string Password { get; init; } = "guest";
    public string VirtualHost { get; init; } = "/";
    public string QueueName { get; init; } = "faultlens.logs.ingest";
    public string DeadLetterExchangeName { get; init; } = "faultlens.logs.dlx";
    public string DeadLetterQueueName { get; init; } = "faultlens.logs.ingest.dlq";
    public string DeadLetterRoutingKey { get; init; } = "faultlens.logs.ingest.dlq";
    public int MaxRetries { get; init; } = 3;
}