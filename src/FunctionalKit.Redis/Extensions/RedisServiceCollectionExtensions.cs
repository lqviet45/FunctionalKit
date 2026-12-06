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
    /// Registers Redis with an explicit connection string, for example <c>localhost:6379</c> or
    /// <c>redis://:password@host:6379/0</c> (the URL form most hosting providers give out).
    /// </summary>
    public static IServiceCollection AddFunctionalKitRedis(this IServiceCollection services,
        string connectionString,
        string? instanceName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = NormalizeConnectionString(connectionString);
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

    /// <summary>
    /// Turns a <c>redis://</c> or <c>rediss://</c> URL (<c>redis://user:password@host:port/database</c>) into the
    /// StackExchange.Redis form (<c>host:port,user=...,password=...,defaultDatabase=...,ssl=true</c>).
    /// Any other value is returned unchanged.
    /// </summary>
    /// <exception cref="UriFormatException">The value starts with redis:// but is not a valid URL.</exception>
    public static string NormalizeConnectionString(string connectionString)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        var value = connectionString.Trim();
        var tls = value.StartsWith("rediss://", StringComparison.OrdinalIgnoreCase);
        if (!tls && !value.StartsWith("redis://", StringComparison.OrdinalIgnoreCase))
            return connectionString;

        var uri = new Uri(value, UriKind.Absolute);
        if (string.IsNullOrEmpty(uri.Host))
            throw new UriFormatException("The URL has no host name.");

        var parts = new List<string> { $"{uri.Host}:{(uri.Port > 0 ? uri.Port : 6379)}" };
        if (uri.UserInfo.Length > 0)
        {
            var separator = uri.UserInfo.IndexOf(':');
            var user = Uri.UnescapeDataString(separator < 0 ? uri.UserInfo : uri.UserInfo[..separator]);
            var password = separator < 0 ? null : Uri.UnescapeDataString(uri.UserInfo[(separator + 1)..]);
            if (password is null)
            {
                // redis://secret@host is the older password-only form.
                password = user;
                user = "";
            }
            if (user.Length > 0) parts.Add("user=" + user);
            if (password.Length > 0) parts.Add("password=" + password);
        }

        var database = uri.AbsolutePath.Trim('/');
        if (database.Length > 0)
        {
            if (!int.TryParse(database, out var number) || number < 0)
                throw new UriFormatException($"\"/{database}\" is not a database number.");
            parts.Add("defaultDatabase=" + number);
        }

        if (tls)
            parts.Add("ssl=true");
        return string.Join(",", parts);
    }
}
