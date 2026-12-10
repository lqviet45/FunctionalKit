using FunctionalKit.Configuration;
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
/// <see cref="FunctionalKitCacheOptions"/> can turn the memory level off (Redis only) or shorten it.
/// Failed responses (see <see cref="CachePolicy{T}"/>) are returned but never stored.
/// </summary>
public class QueryCachingBehavior<TQuery, TResponse> : IQueryPipelineBehavior<TQuery, TResponse>
    where TQuery : IQuery<TResponse>, ICacheable
{
    private readonly HybridCache _cache;
    private readonly FunctionalKitCacheOptions _options;

    public QueryCachingBehavior(HybridCache cache) : this(cache, new FunctionalKitCacheOptions())
    {
    }

    public QueryCachingBehavior(HybridCache cache, FunctionalKitCacheOptions options)
    {
        _cache = cache;
        _options = options;
    }

    public async Task<TResponse> HandleAsync(TQuery query, Func<Task<TResponse>> next, CancellationToken cancellationToken = default)
    {
        var options = new HybridCacheEntryOptions
        {
            Expiration = query.CacheDuration,
            LocalCacheExpiration = _options.LocalExpiration(query.CacheDuration),
            Flags = _options.Memory.Enabled ? null : HybridCacheEntryFlags.DisableLocalCache
        };

        try
        {
            return await _cache.GetOrCreateAsync(
                query.CacheKey,
                next,
                static async (factory, _) =>
                {
                    var response = await factory().ConfigureAwait(false);
                    // HybridCache stores whatever the factory returns, and stores nothing when it throws.
                    // Throwing is the only way to hand a failure back without caching it.
                    if (!CachePolicy<TResponse>.ShouldCache(response))
                        throw new UncacheableResponseException(response);
                    return response;
                },
                options,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (UncacheableResponseException ex)
        {
            return ex.Response;
        }
    }

    private sealed class UncacheableResponseException(TResponse response) : Exception
    {
        public TResponse Response { get; } = response;
    }
}
