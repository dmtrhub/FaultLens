using FaultLens.Application.Abstractions.AI;
using FaultLens.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace FaultLens.IntegrationTests;

public sealed class FaultLensWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private static readonly SemaphoreSlim MigrationLock = new(1, 1);

    private readonly PostgreSqlContainer _postgresContainer = new PostgreSqlBuilder("pgvector/pgvector:pg16")
        .WithDatabase("faultlens_integration_db")
        .WithUsername("faultlens_test")
        .WithPassword("faultlens_test_pass")
        .Build();

    private readonly RabbitMqContainer _rabbitMqContainer = new RabbitMqBuilder("rabbitmq:3.13-management-alpine")
        .WithUsername("faultlens_mq_test")
        .WithPassword("faultlens_mq_pass")
        .Build();

    private string? _pgConnectionString;
    private string? _rabbitHost;
    private string? _rabbitPort;

    public string RabbitHost => _rabbitHost ?? throw new InvalidOperationException("RabbitMQ host is not initialized.");
    public int RabbitPort => int.TryParse(_rabbitPort, out var port) ? port : 5672;
    public string PostgresConnectionString => _pgConnectionString ?? throw new InvalidOperationException("Postgres connection string is not initialized.");

    public async Task InitializeAsync()
    {
        await Task.WhenAll(
            _postgresContainer.StartAsync(),
            _rabbitMqContainer.StartAsync());

        _pgConnectionString = _postgresContainer.GetConnectionString();
        _rabbitHost = _rabbitMqContainer.Hostname;
        _rabbitPort = _rabbitMqContainer.GetMappedPublicPort(5672).ToString();

        Environment.SetEnvironmentVariable("POSTGRES_CONNECTION_STRING", _pgConnectionString);
        Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", _pgConnectionString);
        Environment.SetEnvironmentVariable("RabbitMq__HostName", _rabbitHost);
        Environment.SetEnvironmentVariable("RabbitMq__Port", _rabbitPort);
        Environment.SetEnvironmentVariable("RabbitMq__UserName", "faultlens_mq_test");
        Environment.SetEnvironmentVariable("RabbitMq__Password", "faultlens_mq_pass");
        Environment.SetEnvironmentVariable("RabbitMq__VirtualHost", "/");

        _ = Services;

        await MigrationLock.WaitAsync();
        try
        {
            using var scope = Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await dbContext.Database.MigrateAsync();
        }
        finally
        {
            MigrationLock.Release();
        }
    }

    public new async Task DisposeAsync()
    {
        Environment.SetEnvironmentVariable("POSTGRES_CONNECTION_STRING", null);
        Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", null);
        Environment.SetEnvironmentVariable("RabbitMq__HostName", null);
        Environment.SetEnvironmentVariable("RabbitMq__Port", null);
        Environment.SetEnvironmentVariable("RabbitMq__UserName", null);
        Environment.SetEnvironmentVariable("RabbitMq__Password", null);
        Environment.SetEnvironmentVariable("RabbitMq__VirtualHost", null);

        await base.DisposeAsync();
        await Task.WhenAll(
            _postgresContainer.DisposeAsync().AsTask(),
            _rabbitMqContainer.DisposeAsync().AsTask());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, configBuilder) =>
        {
            var pgConn = _pgConnectionString ?? Environment.GetEnvironmentVariable("POSTGRES_CONNECTION_STRING");
            var rabbitHost = _rabbitHost ?? Environment.GetEnvironmentVariable("RabbitMq__HostName");
            var rabbitPort = _rabbitPort ?? Environment.GetEnvironmentVariable("RabbitMq__Port");

            var overrides = new Dictionary<string, string?>();

            if (!string.IsNullOrWhiteSpace(pgConn))
            {
                overrides["ConnectionStrings:Postgres"] = pgConn;
                overrides["POSTGRES_CONNECTION_STRING"] = pgConn;
            }

            if (!string.IsNullOrWhiteSpace(rabbitHost))
            {
                overrides["RabbitMq:HostName"] = rabbitHost;
                overrides["RabbitMq:Port"] = rabbitPort;
                overrides["RabbitMq:UserName"] = "faultlens_mq_test";
                overrides["RabbitMq:Password"] = "faultlens_mq_pass";
                overrides["RabbitMq:VirtualHost"] = "/";
            }

            if (overrides.Count > 0)
            {
                configBuilder.AddInMemoryCollection(overrides);
            }
        });

        builder.ConfigureServices(services =>
        {
            var pgConn = _pgConnectionString ?? Environment.GetEnvironmentVariable("POSTGRES_CONNECTION_STRING");
            if (!string.IsNullOrWhiteSpace(pgConn))
            {
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.RemoveAll<ApplicationDbContext>();

                services.AddDbContext<ApplicationDbContext>(options =>
                    options.UseNpgsql(
                        pgConn,
                        npgsqlOptions => npgsqlOptions.UseVector()));
            }

            services.RemoveAll<ITextEmbeddingService>();
            services.AddSingleton<ITextEmbeddingService, FakeDeterministicEmbeddingService>();
        });
    }
}

[CollectionDefinition("Integration")]
public sealed class IntegrationCollection : ICollectionFixture<FaultLensWebApplicationFactory>
{
}