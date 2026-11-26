using FaultLens.Application.Abstractions.Caching;
using FaultLens.Application.Abstractions.Messaging;
using FaultLens.Infrastructure.Caching;
using FaultLens.Infrastructure.Messaging;
using FaultLens.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pgvector.EntityFrameworkCore;
using StackExchange.Redis;

namespace FaultLens.Infrastructure.DependencyInjection;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres")
                               ?? Environment.GetEnvironmentVariable("POSTGRES_CONNECTION_STRING")
                               ?? throw new InvalidOperationException(
                                   "Configure the PostgreSQL connection with ConnectionStrings:Postgres or POSTGRES_CONNECTION_STRING.");

        services.AddDbContext<ApplicationDbContext>(options => options
            .UseNpgsql(connectionString, npgsql => npgsql.UseVector()));

        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.AddSingleton<ILogMessagePublisher, RabbitMqLogPublisher>();

        var redisConnection = configuration.GetConnectionString("Redis")
                              ?? Environment.GetEnvironmentVariable("REDIS_CONNECTION_STRING")
                              ?? "localhost:6379";

        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisConnection));
        services.AddSingleton<IIngestRateLimiter, RedisIngestRateLimiter>();

        return services;
    }
}