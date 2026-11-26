using FaultLens.Infrastructure.DependencyInjection;
using FaultLens.Worker.Workers;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateLogger();

try
{
    var builder = Host.CreateApplicationBuilder(args);
    var seqServerUrl = builder.Configuration["Serilog:SeqServerUrl"]
                       ?? Environment.GetEnvironmentVariable("SEQ_SERVER_URL")
                       ?? "http://localhost:5341";

    // Serilog & observability
    builder.Services.AddSerilog((_, loggerConfiguration) => loggerConfiguration
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Application", "FaultLens.Worker")
        .WriteTo.Console()
        .WriteTo.Seq(seqServerUrl));

    // Infrastructure & background workers
    builder.Services.AddInfrastructure(builder.Configuration);
    builder.Services.AddHostedService<LogIngestionWorker>();

    using var host = builder.Build();
    await host.RunAsync();
}
catch (HostAbortedException)
{
    // EF Core CLI namerno prekida host nakon build-a DI kontejnera
}
catch (Exception exception)
{
    Log.Fatal(exception, "FaultLens.Worker terminated unexpectedly.");
    throw;
}
finally
{
    Log.CloseAndFlush();
}