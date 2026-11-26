using FaultLens.Api.Endpoints;
using FaultLens.Api.ExceptionHandling;
using FaultLens.Api.Middleware;
using FaultLens.Application.Logs;
using FaultLens.Infrastructure.DependencyInjection;
using FluentValidation;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    var seqServerUrl = builder.Configuration["Serilog:SeqServerUrl"]
        ?? Environment.GetEnvironmentVariable("SEQ_SERVER_URL")
        ?? "http://localhost:5341";

    builder.Services.AddSerilog((_, loggerConfiguration) => loggerConfiguration
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Application", "FaultLens.Api")
        .WriteTo.Console()
        .WriteTo.Seq(seqServerUrl));
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
    builder.Services.AddProblemDetails();
    builder.Services.AddOpenApi();
    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddValidatorsFromAssemblyContaining<IngestLogCommandValidator>();

    var app = builder.Build();

    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseExceptionHandler();

    if (!app.Environment.IsDevelopment())
    {
        app.UseHttpsRedirection();
    }

    app.MapOpenApi();
    app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));
    app.MapLogsEndpoints();

    await app.RunAsync();
}
catch (Exception exception)
{
    Log.Fatal(exception, "FaultLens.Api terminated unexpectedly.");
    throw;
}
finally
{
    Log.CloseAndFlush();
}
