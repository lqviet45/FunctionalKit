using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers Redis as the distributed cache. FunctionalKit's query caching (HybridCache) picks it up
/// automatically as its second level, so cached queries are shared between app instances.
/// </summary>
public static class RedisServiceCollectionExtensions
{
    /// <summary>Connection string names tried, in order, by <see cref="FindRedisConnectionString"/>.</summary>
    public static readonly IReadOnlyList<string> ConventionalNames = ["Redis", "Cache"];

    /// <summary>
    /// Registers Redis with an explicit connection string, for example <c>localhost:6379</c>.
    /// </summary>
    public static IServiceCollection AddFunctionalKitRedis(this IServiceCollection services,
        string connectionString,
        string? instanceName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = connectionString;
            options.InstanceName = instanceName ?? "fk:";
        });
        return services;
    }

    /// <summary>
    /// Registers Redis when <c>ConnectionStrings:Redis</c> (or <c>Cache</c>) is set, and does nothing otherwise.
    /// Returns true when Redis was registered.
    /// </summary>
    public static bool TryAddFunctionalKitRedis(this IServiceCollection services, IConfiguration configuration,
        string? instanceName = null)
    {
        var connectionString = FindRedisConnectionString(configuration);
        if (connectionString is null)
            return false;

        services.AddFunctionalKitRedis(connectionString, instanceName);
        return true;
    }

    /// <summary>
    /// Returns the first non-empty connection string among <see cref="ConventionalNames"/>, or null.
    /// </summary>
    public static string? FindRedisConnectionString(IConfiguration configuration) =>
        ConventionalNames
            .Select(configuration.GetConnectionString)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
