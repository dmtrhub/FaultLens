using FaultLens.Application.Abstractions.AI;
using FaultLens.Application.Incidents;
using FaultLens.Domain.Entities;
using FaultLens.Domain.Enums;
using FaultLens.Api.Hubs;
using FaultLens.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Microsoft.AspNetCore.SignalR;

namespace FaultLens.Api.Endpoints;

public static class IncidentsEndpoints
{
    public static IEndpointRouteBuilder MapIncidentsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/incidents")
            .WithTags("Incidents");

        group.MapGet("/", async (
                string? serviceName,
                string? environment,
                IncidentStatus? status,
                int page = 1,
                int pageSize = 20,
                ApplicationDbContext dbContext = null!,
                CancellationToken cancellationToken = default) =>
        {
            var currentPage = page <= 0 ? 1 : page;
            var currentPageSize = pageSize <= 0 ? 20 : Math.Min(pageSize, 100);

            var query = dbContext.Incidents.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(serviceName))
            {
                var normalizedService = serviceName.Trim();
                query = query.Where(i => i.ServiceName == normalizedService);
            }

            if (!string.IsNullOrWhiteSpace(environment))
            {
                var normalizedEnv = environment.Trim();
                query = query.Where(i => i.Environment == normalizedEnv);
            }

            if (status.HasValue)
            {
                query = query.Where(i => i.Status == status.Value);
            }

            var totalCount = await query.CountAsync(cancellationToken);

            var items = await query
                .OrderByDescending(i => i.UpdatedAt)
                .Skip((currentPage - 1) * currentPageSize)
                .Take(currentPageSize)
                .Select(i => new IncidentSummaryDto(
                    i.Id,
                    i.Title,
                    i.ServiceName,
                    i.Environment,
                    i.Severity,
                    i.Status,
                    i.LinkedLogCount,
                    i.TriageSummary,
                    i.RootCauseSummary,
                    i.CreatedAt,
                    i.UpdatedAt,
                    i.ResolvedAt))
                .ToListAsync(cancellationToken);

            return Results.Ok(new PagedIncidentsResponse(
                items,
                currentPage,
                currentPageSize,
                totalCount));
        })
        .WithName("GetIncidents");

        group.MapGet("/{id:guid}", async (
            Guid id,
            ApplicationDbContext dbContext,
            CancellationToken cancellationToken) =>
        {
            var incident = await dbContext.Incidents
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

            if (incident is null)
            {
                return Results.NotFound();
            }

            var linkedLogs = await dbContext.IncidentLogLinks
                .AsNoTracking()
                .Where(link => link.IncidentId == id)
                .OrderByDescending(link => link.CreatedAt)
                .Take(20)
                .Join(
                    dbContext.LogEntries.AsNoTracking(),
                    link => link.LogEntryId,
                    log => log.Id,
                    (_, log) => new LinkedLogDto(
                        log.Id,
                        log.Severity,
                        log.Message,
                        log.StackTrace,
                        log.OccurredAt))
                .ToListAsync(cancellationToken);

            return Results.Ok(new IncidentDetailDto(
                incident.Id,
                incident.Title,
                incident.ServiceName,
                incident.Environment,
                incident.Severity,
                incident.Status,
                incident.LinkedLogCount,
                incident.TriageSummary,
                incident.RootCauseSummary,
                incident.CreatedAt,
                incident.UpdatedAt,
                incident.ResolvedAt,
                linkedLogs));
        })
        .WithName("GetIncidentById");

        group.MapPatch("/{id:guid}/resolve", async (
            Guid id,
            ResolveIncidentRequest request,
            ApplicationDbContext dbContext,
            ITextEmbeddingService embeddingService,
            IHubContext<IncidentsHub> hubContext,
            CancellationToken cancellationToken) =>
                {
                    if (string.IsNullOrWhiteSpace(request.Title) ||
                        string.IsNullOrWhiteSpace(request.ResolutionSummary))
                    {
                        return Results.ValidationProblem(new Dictionary<string, string[]>
                        {
                            ["Title"] = string.IsNullOrWhiteSpace(request.Title) ? ["Title is required."] : [],
                            ["ResolutionSummary"] = string.IsNullOrWhiteSpace(request.ResolutionSummary) ? ["ResolutionSummary is required."] : []
                        });
                    }

                    var incident = await dbContext.Incidents
                        .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

                    if (incident is null)
                    {
                        return Results.NotFound();
                    }

                    var now = DateTimeOffset.UtcNow;
                    incident.Status = IncidentStatus.Resolved;
                    incident.ResolvedAt = now;
                    incident.UpdatedAt = now;

                    if (!string.IsNullOrWhiteSpace(request.RootCauseConfirmed))
                    {
                        incident.RootCauseSummary = request.RootCauseConfirmed.Trim();
                    }

                    var symptomsText = string.IsNullOrWhiteSpace(request.Symptoms)
                        ? $"{incident.ServiceName} ({incident.Environment}): {incident.Title}"
                        : request.Symptoms.Trim();

                    var embeddingInput = $"{request.Title.Trim()}\nSymptoms: {symptomsText}\nResolution: {request.ResolutionSummary.Trim()}";
                    var embeddingVector = await embeddingService.GenerateEmbeddingAsync(embeddingInput, cancellationToken);

                    var runbookEntry = new RunbookEntry
                    {
                        Title = request.Title.Trim(),
                        Symptoms = symptomsText,
                        ResolutionSteps = request.ResolutionSummary.Trim(),
                        Embedding = embeddingVector is not null ? new Vector(embeddingVector) : null
                    };

                    dbContext.RunbookEntries.Add(runbookEntry);
                    await dbContext.SaveChangesAsync(cancellationToken);

                    var resolvedEvent = new
                    {
                        IncidentId = incident.Id,
                        incident.Status,
                        incident.ResolvedAt,
                        RunbookEntryId = runbookEntry.Id,
                        EmbeddingGenerated = runbookEntry.Embedding is not null
                    };

                    await hubContext.Clients.All.SendAsync("IncidentResolved", resolvedEvent, cancellationToken);
                    await hubContext.Clients.Group($"incident:{incident.Id}").SendAsync("IncidentResolved", resolvedEvent, cancellationToken);

                    return Results.Ok(new ResolveIncidentResponse(
                        incident.Id,
                        incident.Status,
                        incident.ResolvedAt,
                        runbookEntry.Id,
                        runbookEntry.Embedding is not null));
                })
        .WithName("ResolveIncident");

        group.MapPatch("/{id:guid}/status", async (
                Guid id,
                UpdateIncidentStatusRequest request,
                ApplicationDbContext dbContext,
                IHubContext<IncidentsHub> hubContext,
                CancellationToken cancellationToken) =>
            {
                var incident = await dbContext.Incidents
                    .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);

                if (incident is null)
                {
                    return Results.NotFound();
                }

                var now = DateTimeOffset.UtcNow;
                incident.Status = request.Status;
                incident.UpdatedAt = now;
                incident.ResolvedAt = request.Status == IncidentStatus.Resolved
                    ? (incident.ResolvedAt ?? now)
                    : null;

                await dbContext.SaveChangesAsync(cancellationToken);

                var statusEvent = new
                {
                    IncidentId = incident.Id,
                    incident.Status,
                    incident.UpdatedAt,
                    incident.ResolvedAt
                };

                await hubContext.Clients.All.SendAsync("IncidentStatusChanged", statusEvent, cancellationToken);
                await hubContext.Clients.Group($"incident:{incident.Id}").SendAsync("IncidentStatusChanged", statusEvent, cancellationToken);

                return Results.Ok(new UpdateIncidentStatusResponse(
                    incident.Id,
                    incident.Status,
                    incident.UpdatedAt,
                    incident.ResolvedAt));
            })
            .WithName("UpdateIncidentStatus");

        return app;
    }
}