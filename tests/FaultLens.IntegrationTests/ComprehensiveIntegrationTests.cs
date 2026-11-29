using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FaultLens.Application.Incidents;
using FaultLens.Application.Logs;
using FaultLens.Domain.Entities;
using FaultLens.Domain.Enums;
using FaultLens.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FaultLens.IntegrationTests;

[Collection("Integration")]
public sealed class ComprehensiveIntegrationTests(FaultLensWebApplicationFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task IngestLog_WithInvalidPayload_ReturnsValidationProblem400()
    {
        var invalidCommand = new IngestLogCommand(
            ServiceName: "",
            Environment: "",
            Level: "",
            Message: "",
            Exception: null,
            TraceId: null,
            Timestamp: null);

        var response = await _client.PostAsJsonAsync("/api/v1/logs/ingest", invalidCommand);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task IngestLog_ExceedingRateLimit_Returns429TooManyRequests()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/logs/ingest");
        request.Headers.Add("X-Api-Key", "rate-limit-test-key");

        var command = new IngestLogCommand(
            ServiceName: "rate-limit-service",
            Environment: "staging",
            Level: "Warning",
            Message: "Rate limit burst test log",
            Exception: null,
            TraceId: "trace-rate-limit",
            Timestamp: DateTimeOffset.UtcNow);
        request.Content = JsonContent.Create(command);

        HttpStatusCode? lastStatus = null;

        // Prag u LogsEndpoints je maxPerMinute: 300; šaljemo u krugu da brzo pogodimo 429
        for (var i = 0; i < 310; i++)
        {
            using var burstReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/logs/ingest");
            burstReq.Headers.Add("X-Api-Key", "rate-limit-test-key");
            burstReq.Content = JsonContent.Create(command with
            {
                Message = $"Rate limit burst test log #{i}"
            });

            var res = await _client.SendAsync(burstReq);
            lastStatus = res.StatusCode;

            if (res.StatusCode == HttpStatusCode.TooManyRequests)
            {
                break;
            }
        }

        lastStatus.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task GetIncidents_WithFiltersAndPagination_ReturnsFilteredPage()
    {
        var targetService = $"svc-filter-{Guid.NewGuid():N}";
        var otherService = $"svc-other-{Guid.NewGuid():N}";

        await SeedIncidentAsync(targetService, "production", "Incident 1", IncidentStatus.Open);
        await SeedIncidentAsync(targetService, "production", "Incident 2", IncidentStatus.Open);
        await SeedIncidentAsync(targetService, "staging", "Incident 3", IncidentStatus.Open);
        await SeedIncidentAsync(otherService, "production", "Incident 4", IncidentStatus.Open);

        var response = await _client.GetAsync(
            $"/api/v1/incidents?serviceName={Uri.EscapeDataString(targetService)}&environment=production&page=1&pageSize=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("totalCount").GetInt32().Should().Be(2);
        body.GetProperty("page").GetInt32().Should().Be(1);
        body.GetProperty("pageSize").GetInt32().Should().Be(1);
        body.GetProperty("items").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task GetIncidentById_WhenExistsWithLinkedLogs_Returns200AndLogs()
    {
        var (incidentId, _) = await SeedIncidentWithLinkedLogAsync(
            serviceName: "checkout-api",
            environment: "production",
            title: "Payment provider 502",
            logMessage: "Upstream gateway returned 502 Bad Gateway");

        var response = await _client.GetAsync($"/api/v1/incidents/{incidentId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("id").GetGuid().Should().Be(incidentId);
        body.GetProperty("linkedLogCount").GetInt32().Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task SearchRunbooks_RespectsLimitParameter()
    {
        var firstResolve = new ResolveIncidentRequest(
            Title: $"Runbook A {Guid.NewGuid():N}",
            ResolutionSummary: "Increased connection pool max size.",
            RootCauseConfirmed: "Connection pool exhaustion.",
            Symptoms: "Npgsql timeout waiting for pool");

        var secondResolve = new ResolveIncidentRequest(
            Title: $"Runbook B {Guid.NewGuid():N}",
            ResolutionSummary: "Cleared stale Redis keys.",
            RootCauseConfirmed: "Cache key corruption.",
            Symptoms: "Redis serialization error on read");

        var incA = await SeedIncidentAsync("db-service", "production", "Pool timeout", IncidentStatus.Open);
        var incB = await SeedIncidentAsync("cache-service", "production", "Redis error", IncidentStatus.Open);

        (await _client.PatchAsJsonAsync($"/api/v1/incidents/{incA}/resolve", firstResolve))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.PatchAsJsonAsync($"/api/v1/incidents/{incB}/resolve", secondResolve))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var searchResponse = await _client.GetAsync("/api/v1/runbooks/search?q=timeout%20connection%20cache&limit=1");
        searchResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var searchJson = await searchResponse.Content.ReadFromJsonAsync<JsonElement>();
        var arrayProperty = searchJson.ValueKind == JsonValueKind.Array
            ? searchJson
            : searchJson.EnumerateObject()
                .First(p => p.Value.ValueKind == JsonValueKind.Array)
                .Value;

        arrayProperty.GetArrayLength().Should().Be(1);
    }

    private async Task<Guid> SeedIncidentAsync(
        string serviceName,
        string environment,
        string title,
        IncidentStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var incident = new Incident
        {
            ServiceName = serviceName,
            Environment = environment,
            Title = title,
            Severity = IncidentSeverity.High,
            Status = status
        };

        dbContext.Incidents.Add(incident);
        await dbContext.SaveChangesAsync();
        return incident.Id;
    }

    private async Task<(Guid IncidentId, Guid LogId)> SeedIncidentWithLinkedLogAsync(
        string serviceName,
        string environment,
        string title,
        string logMessage)
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var now = DateTimeOffset.UtcNow;
        var incident = new Incident
        {
            ServiceName = serviceName,
            Environment = environment,
            Title = title,
            Severity = IncidentSeverity.Critical,
            Status = IncidentStatus.Open,
            LinkedLogCount = 1
        };

        var logEntry = new LogEntry
        {
            ServiceName = serviceName,
            Environment = environment,
            Severity = LogSeverity.Error,
            Message = logMessage,
            FingerprintHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(logMessage))),
            OccurredAt = now
        };

        dbContext.Incidents.Add(incident);
        dbContext.LogEntries.Add(logEntry);
        await dbContext.SaveChangesAsync();

        var link = new IncidentLogLink
        {
            IncidentId = incident.Id,
            LogEntryId = logEntry.Id
        };

        dbContext.IncidentLogLinks.Add(link);
        await dbContext.SaveChangesAsync();

        return (incident.Id, logEntry.Id);
    }
}