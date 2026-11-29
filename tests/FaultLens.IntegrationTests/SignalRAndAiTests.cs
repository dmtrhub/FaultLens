using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FaultLens.Application.Incidents;
using FaultLens.Domain.Entities;
using FaultLens.Domain.Enums;
using FaultLens.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FaultLens.IntegrationTests;

[Collection("Integration")]
public sealed class SignalRAndAiTests(FaultLensWebApplicationFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task ResolveAndStatusChange_EmitSignalREvents_AndPersistVectorEmbedding()
    {
        var incidentId = await SeedIncidentAsync(
            serviceName: "billing-worker",
            environment: "production",
            title: "Deadlock while processing invoice batch");

        var statusEvents = new List<JsonElement>();
        var resolvedEvents = new List<JsonElement>();

        var hubConnection = new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/incidents", options =>
            {
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();

        hubConnection.On<JsonElement>("IncidentStatusChanged", payload =>
        {
            lock (statusEvents)
            {
                statusEvents.Add(payload.Clone());
            }
        });

        hubConnection.On<JsonElement>("IncidentResolved", payload =>
        {
            lock (resolvedEvents)
            {
                resolvedEvents.Add(payload.Clone());
            }
        });

        await hubConnection.StartAsync();

        try
        {
            var statusResponse = await _client.PatchAsJsonAsync(
                $"/api/v1/incidents/{incidentId}/status",
                new UpdateIncidentStatusRequest(IncidentStatus.Investigating));
            statusResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            var resolveRequest = new ResolveIncidentRequest(
                Title: "Invoice batch deadlock fix",
                ResolutionSummary: "Ordered lock acquisition by invoice ID and reduced batch size.",
                RootCauseConfirmed: "Two workers locked rows in opposite order.",
                Symptoms: "Deadlock while processing invoice batch");

            var resolveResponse = await _client.PatchAsJsonAsync(
                $"/api/v1/incidents/{incidentId}/resolve",
                resolveRequest);
            resolveResponse.StatusCode.Should().Be(HttpStatusCode.OK);

            var resolvedPayload = await resolveResponse.Content.ReadFromJsonAsync<ResolveIncidentResponse>();
            resolvedPayload.Should().NotBeNull();
            resolvedPayload!.EmbeddingGenerated.Should().BeTrue();

            // Kratko čekanje na isporuku SignalR događaja ka klijentu
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < deadline && (statusEvents.Count == 0 || resolvedEvents.Count == 0))
            {
                await Task.Delay(50);
            }

            statusEvents.Should().NotBeEmpty();
            resolvedEvents.Should().NotBeEmpty();

            // Provera da vektor embedding (dimenzije 768) stvarno postoji u Postgres tabeli runbook_entries
            using var scope = factory.Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var savedRunbook = await dbContext.RunbookEntries
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == resolvedPayload.RunbookEntryId);

            savedRunbook.Should().NotBeNull();
            savedRunbook!.Embedding.Should().NotBeNull();
            savedRunbook.Embedding!.ToArray().Should().HaveCount(768);
        }
        finally
        {
            await hubConnection.DisposeAsync();
        }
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
            Severity = IncidentSeverity.Critical,
            Status = IncidentStatus.Open
        };

        dbContext.Incidents.Add(incident);
        await dbContext.SaveChangesAsync();
        return incident.Id;
    }
}