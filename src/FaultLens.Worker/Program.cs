using FaultLens.Worker;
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

    builder.Services.AddSerilog((_, loggerConfiguration) => loggerConfiguration
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Application", "FaultLens.Worker")
        .WriteTo.Console()
        .WriteTo.Seq(seqServerUrl));
    builder.Services.AddHostedService<Worker>();

    using var host = builder.Build();
    await host.RunAsync();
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
