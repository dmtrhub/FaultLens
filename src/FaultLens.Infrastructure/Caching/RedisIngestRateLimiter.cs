using FaultLens.Application.Abstractions.Caching;
using StackExchange.Redis;

namespace FaultLens.Infrastructure.Caching;

public sealed class RedisIngestRateLimiter : IIngestRateLimiter
{
    private readonly IConnectionMultiplexer _redis;

    public RedisIngestRateLimiter(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public async Task<bool> IsAllowedAsync(string clientKey, int maxPerMinute, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var db = _redis.GetDatabase();
        var window = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmm");
        var key = $"faultlens:rl:{clientKey}:{window}";

        var current = await db.StringIncrementAsync(key);
        if (current == 1)
        {
            await db.KeyExpireAsync(key, TimeSpan.FromSeconds(75));
        }

        return current <= maxPerMinute;
    }
}