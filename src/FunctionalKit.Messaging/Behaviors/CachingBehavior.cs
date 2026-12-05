using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;
using Microsoft.Extensions.Caching.Hybrid;

namespace FunctionalKit.Behaviors;

/// <summary>
/// Marks a query whose response can be cached.
/// </summary>
public interface ICacheable
{
    /// <summary>Cache key. Must be unique for the query and its parameters.</summary>
    string CacheKey { get; }

    /// <summary>How long the response stays cached.</summary>
    TimeSpan CacheDuration { get; }
}

/// <summary>
/// Caches responses of <see cref="ICacheable"/> queries through <see cref="HybridCache"/>.
/// Uses memory only by default; when an <c>IDistributedCache</c> such as Redis is registered,
/// HybridCache uses it as a second level automatically, with no code change.
/// </summary>
public class QueryCachingBehavior<TQuery, TResponse> : IQueryPipelineBehavior<TQuery, TResponse>
    where TQuery : IQuery<TResponse>, ICacheable
{
    private readonly HybridCache _cache;

    public QueryCachingBehavior(HybridCache cache)
    {
        _cache = cache;
    }

    public async Task<TResponse> HandleAsync(TQuery query, Func<Task<TResponse>> next, CancellationToken cancellationToken = default)
    {
        var options = new HybridCacheEntryOptions
        {
            Expiration = query.CacheDuration,
            LocalCacheExpiration = query.CacheDuration
        };

        return await _cache.GetOrCreateAsync(
            query.CacheKey,
            next,
            static async (factory, _) => await factory().ConfigureAwait(false),
            options,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
