using FunctionalKit.Behaviors;
using FunctionalKit.Configuration;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace FunctionalKit.Tests;

public record CountedQuery(string Key) : IQuery<int>, ICacheable
{
    public string CacheKey => "counted:" + Key;
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(5);
}

// Self-contained (other tests scan this assembly too): counts calls per key, and each test uses its own key.
public class CountedQueryHandler : IQueryHandler<CountedQuery, int>
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Calls = new();

    public Task<int> HandleAsync(CountedQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult(Calls.AddOrUpdate(query.Key, 1, static (_, n) => n + 1));
}

public class CacheOptionsTests
{
    private static IHost Build(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.AddFunctionalKit();
        return builder.Build();
    }

    [Fact]
    public void Memory_is_on_by_default()
    {
        using var host = Build([]);
        var cache = host.Services.GetRequiredService<FunctionalKitCacheOptions>();
        Assert.True(cache.Memory.Enabled);
        var defaults = host.Services.GetRequiredService<IOptions<HybridCacheOptions>>().Value.DefaultEntryOptions;
        Assert.False(((defaults?.Flags ?? HybridCacheEntryFlags.None) & HybridCacheEntryFlags.DisableLocalCache) != 0);
    }

    [Fact]
    public void Memory_can_be_turned_off_when_redis_is_configured()
    {
        using var host = Build(new()
        {
            ["ConnectionStrings:Redis"] = "localhost:6379",
            ["FunctionalKit:Cache:Memory:Enabled"] = "false"
        });

        Assert.Equal("redis", host.Services.GetRequiredService<FunctionalKitSetup>().Cache);
        Assert.False(host.Services.GetRequiredService<FunctionalKitCacheOptions>().Memory.Enabled);
        // HybridCache's own defaults follow, so code that injects HybridCache directly skips memory too.
        var defaults = host.Services.GetRequiredService<IOptions<HybridCacheOptions>>().Value.DefaultEntryOptions;
        Assert.Equal(HybridCacheEntryFlags.DisableLocalCache, defaults!.Flags! & HybridCacheEntryFlags.DisableLocalCache);
    }

    [Fact]
    public async Task Memory_stays_on_with_a_warning_when_there_is_no_redis()
    {
        using var host = Build(new() { ["FunctionalKit:Cache:Memory:Enabled"] = "false" });

        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("memory", setup.Cache);
        Assert.Contains(setup.Warnings, w => w.Contains("FunctionalKit:Cache:Memory:Enabled is false"));

        // Still cached: the handler runs once.
        Assert.Equal(1, await Query(host, "a"));
        Assert.Equal(1, await Query(host, "a"));
    }

    [Fact]
    public void Memory_expiration_is_read_from_configuration()
    {
        using var host = Build(new() { ["FunctionalKit:Cache:Memory:Expiration"] = "00:00:30" });
        Assert.Equal(TimeSpan.FromSeconds(30),
            host.Services.GetRequiredService<IOptions<HybridCacheOptions>>().Value.DefaultEntryOptions!.LocalCacheExpiration);
    }

    [Fact]
    public void Unknown_cache_keys_fail_startup()
    {
        var error = Assert.ThrowsAny<Exception>(() => Build(new() { ["FunctionalKit:Cache:Memory:Enabeld"] = "false" }));
        Assert.Contains("FunctionalKit:Cache:Memory:Enabeld", error.Message);
    }

    [Fact]
    public async Task Without_hosting_memory_off_and_no_second_level_caches_nothing()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFunctionalKit(typeof(CacheOptionsTests).Assembly);
        services.AddFunctionalKitCaching(options => options.Memory.Enabled = false);
        await using var provider = services.BuildServiceProvider();

        using var scope = provider.CreateScope();
        var messenger = scope.ServiceProvider.GetRequiredService<IMessenger>();
        Assert.Equal(1, await messenger.QueryAsync(new CountedQuery("b")));
        Assert.Equal(2, await messenger.QueryAsync(new CountedQuery("b")));
    }

    [Fact]
    public async Task Memory_expiration_caps_how_long_an_entry_stays_in_memory()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFunctionalKit(typeof(CacheOptionsTests).Assembly);
        services.AddFunctionalKitCaching(options => options.Memory.Expiration = TimeSpan.FromMilliseconds(200));
        await using var provider = services.BuildServiceProvider();

        using var scope = provider.CreateScope();
        var messenger = scope.ServiceProvider.GetRequiredService<IMessenger>();
        Assert.Equal(1, await messenger.QueryAsync(new CountedQuery("c")));
        Assert.Equal(1, await messenger.QueryAsync(new CountedQuery("c")));
        await Task.Delay(TimeSpan.FromMilliseconds(600));
        Assert.Equal(2, await messenger.QueryAsync(new CountedQuery("c")));
    }

    private static async Task<int> Query(IHost host, string key)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMessenger>().QueryAsync(new CountedQuery(key));
    }
}
