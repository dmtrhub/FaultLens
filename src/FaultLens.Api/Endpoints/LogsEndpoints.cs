using FaultLens.Application.Abstractions.Caching;
using FaultLens.Application.Abstractions.Messaging;
using FaultLens.Application.Logs;
using FluentValidation;

namespace FaultLens.Api.Endpoints;

public static class LogsEndpoints
{
    public static IEndpointRouteBuilder MapLogsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/logs")
            .WithTags("Logs");

        group.MapPost("/ingest", async (
            IngestLogCommand command,
            IValidator<IngestLogCommand> validator,
            IIngestRateLimiter rateLimiter,
            ILogMessagePublisher publisher,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            var validationResult = await validator.ValidateAsync(command, cancellationToken);
            if (!validationResult.IsValid)
            {
                return Results.ValidationProblem(validationResult.ToDictionary());
            }

            var apiKey = httpContext.Request.Headers["X-Api-Key"].FirstOrDefault() ?? "anonymous";
            var allowed = await rateLimiter.IsAllowedAsync(apiKey, maxPerMinute: 300, cancellationToken);
            if (!allowed)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Rate limit exceeded",
                    detail: "Too many log ingestion requests per minute.");
            }

            var correlationId = httpContext.Response.Headers["X-Correlation-Id"].FirstOrDefault()
                ?? httpContext.TraceIdentifier;

            var ingestionId = Guid.NewGuid();
            var message = new LogIngestedMessage(
                IngestionId: ingestionId,
                CorrelationId: correlationId,
                ServiceName: command.ServiceName.Trim(),
                Environment: command.Environment.Trim(),
                Level: command.Level.Trim(),
                Message: command.Message,
                Exception: command.Exception,
                TraceId: command.TraceId,
                OccurredAt: command.Timestamp ?? DateTimeOffset.UtcNow);

            await publisher.PublishAsync(message, cancellationToken);

            return Results.Accepted(
                $"/api/v1/logs/{ingestionId}",
                new IngestLogResponse(ingestionId, correlationId, "Queued"));
        })
        .WithName("IngestLog");

        return app;
    }
}