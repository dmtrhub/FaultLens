using FaultLens.Application.Abstractions.AI;
using FaultLens.Application.Runbooks;
using FaultLens.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace FaultLens.Api.Endpoints;

public static class RunbooksEndpoints
{
    public static IEndpointRouteBuilder MapRunbooksEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/runbooks")
            .WithTags("Runbooks");

        group.MapGet("/search", async (
            string? q,
            int limit,
            ApplicationDbContext dbContext,
            ITextEmbeddingService embeddingService,
            CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(q))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["q"] = ["Query parameter 'q' is required."]
                });
            }

            var topK = limit <= 0 ? 5 : Math.Min(limit, 20);
            var queryText = q.Trim();

            var embeddingArray = await embeddingService.GenerateEmbeddingAsync(queryText, cancellationToken);
            if (embeddingArray is null || embeddingArray.Length == 0)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Embedding unavailable",
                    detail: "Could not generate query embedding for runbook search.");
            }

            var queryVector = new Vector(embeddingArray);

            var matches = await dbContext.RunbookEntries
                .AsNoTracking()
                .Where(r => r.Embedding != null)
                .OrderBy(r => r.Embedding!.CosineDistance(queryVector))
                .Take(topK)
                .Select(r => new RunbookSearchMatchDto(
                    r.Id,
                    r.Title,
                    r.Symptoms,
                    r.ResolutionSteps,
                    r.Embedding!.CosineDistance(queryVector),
                    r.CreatedAt))
                .ToListAsync(cancellationToken);

            return Results.Ok(new RunbookSearchResponse(
                queryText,
                matches));
        })
        .WithName("SearchRunbooks");

        return app;
    }
}