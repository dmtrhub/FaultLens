using FaultLens.Api.Endpoints;
using FaultLens.Api.ExceptionHandling;
using FaultLens.Api.Hubs;
using FaultLens.Api.Middleware;
using FaultLens.Application.Logs;
using FaultLens.Infrastructure.DependencyInjection;
using FluentValidation;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

const string FrontendCorsPolicy = "FrontendCorsPolicy";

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
    builder.Services.AddCors(options =>
    {
        options.AddPolicy(FrontendCorsPolicy, policy =>
        {
            policy
                .WithOrigins("http://localhost:5173", "http://localhost:3000")
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        });
    });
    builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
    builder.Services.AddProblemDetails();
    builder.Services.AddOpenApi();
    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddValidatorsFromAssemblyContaining<IngestLogCommandValidator>();
    builder.Services.AddSignalR();

    var app = builder.Build();

    app.UseMiddleware<CorrelationIdMiddleware>();
    app.UseExceptionHandler();

    if (!app.Environment.IsDevelopment())
    {
        app.UseHttpsRedirection();
    }

    app.MapOpenApi();
    app.UseCors(FrontendCorsPolicy);
    app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }));
    app.MapLogsEndpoints();
    app.MapIncidentsEndpoints();
    app.MapRunbooksEndpoints();
    app.MapHub<IncidentsHub>("/hubs/incidents");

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
