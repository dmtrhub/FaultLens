using System.Net;
using System.Net.Http.Json;
using FaultLens.Application.Incidents;
using FaultLens.Application.Logs;
using FaultLens.Domain.Enums;
using FluentAssertions;

namespace FaultLens.IntegrationTests;

[Collection("Integration")]
public sealed class LogsAndEdgeCasesTests(FaultLensWebApplicationFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task ResolveIncident_WhenMissing_ReturnsNotFound()
    {
        var request = new ResolveIncidentRequest(
            Title: "Unknown incident",
            ResolutionSummary: "Restarted service.",
            RootCauseConfirmed: null,
            Symptoms: null);

        var response = await _client.PatchAsJsonAsync(
            $"/api/v1/incidents/{Guid.NewGuid()}/resolve",
            request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ResolveIncident_WithMissingTitle_ReturnsValidationProblem()
    {
        var request = new ResolveIncidentRequest(
            Title: "",
            ResolutionSummary: "Restarted service.",
            RootCauseConfirmed: null,
            Symptoms: null);

        var response = await _client.PatchAsJsonAsync(
            $"/api/v1/incidents/{Guid.NewGuid()}/resolve",
            request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateIncidentStatus_WhenMissing_ReturnsNotFound()
    {
        var request = new UpdateIncidentStatusRequest(IncidentStatus.Investigating);

        var response = await _client.PatchAsJsonAsync(
            $"/api/v1/incidents/{Guid.NewGuid()}/status",
            request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task IngestLog_WithValidPayload_ReturnsAcceptedOrOk()
    {
        var command = new IngestLogCommand(
            ServiceName: "auth-api",
            Environment: "production",
            Level: "Error",
            Message: "Token validation failed due to expired signing key",
            Exception: "at AuthService.Validate(String token)",
            TraceId: "trace-98765",
            Timestamp: DateTimeOffset.UtcNow);

        var response = await _client.PostAsJsonAsync("/api/v1/logs/ingest", command);

        response.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var payload = await response.Content.ReadFromJsonAsync<IngestLogResponse>();
        payload.Should().NotBeNull();
        payload!.Status.Should().Be("Queued");
    }
}