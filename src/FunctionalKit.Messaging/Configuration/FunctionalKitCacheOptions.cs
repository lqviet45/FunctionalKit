using Microsoft.Extensions.Caching.Hybrid;

namespace FunctionalKit.Configuration;

/// <summary>
/// Settings of FunctionalKit's cache. The cache is <see cref="HybridCache"/>: a first level in the memory of each
/// app instance (L1) and, when an <c>IDistributedCache</c> such as Redis is registered, a shared second level (L2).
/// These settings apply to cached queries (<c>ICacheable</c>) and to every <see cref="HybridCache"/> call made
/// without its own <see cref="HybridCacheEntryOptions"/>.
/// With FunctionalKit.Hosting they are read from the <c>FunctionalKit:Cache</c> section.
/// </summary>
public sealed class FunctionalKitCacheOptions
{
    /// <summary>The in-memory first level (L1).</summary>
    public FunctionalKitMemoryCacheOptions Memory { get; set; } = new();

    /// <summary>
    /// Entry options matching these settings, starting from <paramref name="defaults"/> (the
    /// <see cref="HybridCacheOptions.DefaultEntryOptions"/> already configured, if any).
    /// </summary>
    internal HybridCacheEntryOptions ToDefaultEntryOptions(HybridCacheEntryOptions? defaults) => new()
    {
        Expiration = defaults?.Expiration,
        LocalCacheExpiration = Memory.Expiration ?? defaults?.LocalCacheExpiration,
        Flags = Memory.Enabled
            ? defaults?.Flags
            : (defaults?.Flags ?? HybridCacheEntryFlags.None) | HybridCacheEntryFlags.DisableLocalCache
    };

    /// <summary>How long an entry with the given lifetime stays in memory.</summary>
    internal TimeSpan LocalExpiration(TimeSpan duration) =>
        Memory.Expiration is { } cap && cap < duration ? cap : duration;
}

/// <summary>
/// The in-memory first level (L1) of the cache.
/// </summary>
public sealed class FunctionalKitMemoryCacheOptions
{
    /// <summary>
    /// Keep entries in the memory of each app instance. Default true.
    /// Set it to false to read and write Redis only, so that removing a key from Redis takes effect on every
    /// instance at once (no copy is left behind in memory). With no Redis (no <c>IDistributedCache</c>) there is
    /// nowhere else to cache: FunctionalKit.Hosting then keeps the memory level on and logs a warning.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Longest time an entry stays in memory, for example <c>00:00:30</c>. Entries still live for their full
    /// duration in Redis; a short value here limits how stale one instance's copy can get. Default: no limit
    /// (the entry's own duration).
    /// </summary>
    public TimeSpan? Expiration { get; set; }
}
