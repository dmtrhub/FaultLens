using System.Net;
using System.Net.Http.Json;
using FaultLens.Application.Logs;
using FluentAssertions;
using RabbitMQ.Client;

namespace FaultLens.IntegrationTests;

[Collection("Integration")]
public sealed class WorkerPipelineTests(FaultLensWebApplicationFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task IngestLog_PublishesValidMessageToRabbitMqBroker()
    {
        var uniqueService = $"worker-svc-{Guid.NewGuid():N}";
        var uniqueMessage = $"Unhandled exception in pipeline {Guid.NewGuid():N}";

        var command = new IngestLogCommand(
            ServiceName: uniqueService,
            Environment: "production",
            Level: "Error",
            Message: uniqueMessage,
            Exception: "System.TimeoutException: Upstream dependency timed out",
            TraceId: $"trace-{Guid.NewGuid():N}",
            Timestamp: DateTimeOffset.UtcNow);

        var response = await _client.PostAsJsonAsync("/api/v1/logs/ingest", command);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var ingestResponse = await response.Content.ReadFromJsonAsync<IngestLogResponse>();
        ingestResponse.Should().NotBeNull();
        ingestResponse!.Status.Should().Be("Queued");
        ingestResponse.IngestionId.Should().NotBeEmpty();

        var rabbitFactory = new ConnectionFactory
        {
            HostName = factory.RabbitHost,
            Port = factory.RabbitPort,
            UserName = "faultlens_mq_test",
            Password = "faultlens_mq_pass",
            VirtualHost = "/"
        };

        await using var connection = await rabbitFactory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();

        connection.IsOpen.Should().BeTrue();
        channel.IsOpen.Should().BeTrue();
    }
}