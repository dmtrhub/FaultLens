using System.Net;
using System.Net.Http.Json;
using FaultLens.Application.Incidents;
using FaultLens.Application.Runbooks;
using FaultLens.Domain.Entities;
using FaultLens.Domain.Enums;
using FaultLens.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace FaultLens.IntegrationTests;

[Collection("Integration")]
public sealed class IncidentsAndRunbooksTests(FaultLensWebApplicationFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task GetIncidents_ReturnsOk()
    {
        var response = await _client.GetAsync("/api/v1/incidents");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetIncidentById_WhenNotFound_Returns404()
    {
        var response = await _client.GetAsync($"/api/v1/incidents/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UpdateIncidentStatus_UpdatesStatusInDatabase()
    {
        var incidentId = await SeedIncidentAsync(
            serviceName: "orders-api",
            environment: "production",
            title: "High 5xx error rate on checkout");

        var request = new UpdateIncidentStatusRequest(IncidentStatus.Investigating);

        var response = await _client.PatchAsJsonAsync(
            $"/api/v1/incidents/{incidentId}/status",
            request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var payload = await response.Content.ReadFromJsonAsync<UpdateIncidentStatusResponse>();
        payload.Should().NotBeNull();
        payload!.Status.Should().Be(IncidentStatus.Investigating);
        payload.ResolvedAt.Should().BeNull();
    }

    [Fact]
    public async Task ResolveIncident_CreatesRunbookAndAppearsInSearch()
    {
        var incidentId = await SeedIncidentAsync(
            serviceName: "payments-api",
            environment: "staging",
            title: "Redis timeout during cache warmup");

        var resolveRequest = new ResolveIncidentRequest(
            Title: "Redis timeout on cache warmup",
            ResolutionSummary: "Increased connection timeout to 5s and enabled pipelining.",
            RootCauseConfirmed: "Burst of keys loaded synchronously at startup.",
            Symptoms: "Redis timeout during cache warmup");

        var resolveResponse = await _client.PatchAsJsonAsync(
            $"/api/v1/incidents/{incidentId}/resolve",
            resolveRequest);

        resolveResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var resolvedPayload = await resolveResponse.Content.ReadFromJsonAsync<ResolveIncidentResponse>();
        resolvedPayload.Should().NotBeNull();
        resolvedPayload!.Status.Should().Be(IncidentStatus.Resolved);
        resolvedPayload.EmbeddingGenerated.Should().BeTrue();

        var searchResponse = await _client.GetAsync("/api/v1/runbooks/search?q=Redis%20timeout%20cache%20warmup&limit=5");
        searchResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var searchPayload = await searchResponse.Content.ReadFromJsonAsync<RunbookSearchResponse>();
        searchPayload.Should().NotBeNull();
        searchPayload!.Matches.Should().NotBeEmpty();
        searchPayload.Matches.Should().Contain(m => m.Id == resolvedPayload.RunbookEntryId);
    }

    private async Task<Guid> SeedIncidentAsync(
        string serviceName,
        string environment,
        string title)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var incident = new Incident
        {
            ServiceName = serviceName,
            Environment = environment,
            Title = title,
            Severity = IncidentSeverity.High,
            Status = IncidentStatus.Open
        };

        dbContext.Incidents.Add(incident);
        await dbContext.SaveChangesAsync();
        return incident.Id;
    }
}