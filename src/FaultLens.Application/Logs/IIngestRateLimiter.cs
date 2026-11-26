namespace FaultLens.Application.Abstractions.Caching;

public interface IIngestRateLimiter
{
    Task<bool> IsAllowedAsync(string clientKey, int maxPerMinute, CancellationToken cancellationToken = default);
}