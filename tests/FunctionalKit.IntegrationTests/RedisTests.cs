using FunctionalKit.Behaviors;
using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Hosting;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.IntegrationTests;

public record ProductQuery(int Id) : IQuery<Result<ProductDto>>, ICacheable
{
    public string CacheKey => $"product:{Id}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(5);
}

public record ProductDto(int Id, string Name);

public class ProductLoads
{
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public void Increment() => Interlocked.Increment(ref _count);
}

public class ProductQueryHandler(ProductLoads loads) : IQueryHandler<ProductQuery, Result<ProductDto>>
{
    public Task<Result<ProductDto>> HandleAsync(ProductQuery query, CancellationToken cancellationToken = default)
    {
        loads.Increment();
        return Task.FromResult(query.Id < 0
            ? Result<ProductDto>.Failure($"Product {query.Id} was not found")
            : Result<ProductDto>.Success(new ProductDto(query.Id, $"Product {query.Id}")));
    }
}

[Collection(RedisCollection.Name)]
public class RedisTests(RedisFixture redis)
{
    private Dictionary<string, string?> Settings => new() { ["ConnectionStrings:Redis"] = redis.ConnectionString };

    [Fact]
    public async Task Connection_string_alone_makes_redis_the_distributed_cache()
    {
        using var host = TestHost.Create(Settings);
        await host.StartAsync();

        Assert.Equal("memory + redis", host.Services.GetRequiredService<FunctionalKitSetup>().Cache);

        var cache = host.Services.GetRequiredService<IDistributedCache>();
        Assert.IsAssignableFrom<RedisCache>(cache);

        var key = $"roundtrip:{Guid.NewGuid():N}";
        await cache.SetStringAsync(key, "hello");
        Assert.Equal("hello", await cache.GetStringAsync(key));

        await cache.RemoveAsync(key);
        Assert.Null(await cache.GetStringAsync(key));

        await host.StopAsync();
    }

    [Fact]
    public async Task Cached_query_result_is_shared_between_two_app_instances()
    {
        // Two hosts stand in for two instances of the same service behind a load balancer.
        // They share nothing but the Redis server.
        var loads = new ProductLoads();
        var id = Random.Shared.Next(1_000_000, int.MaxValue);

        using var first = TestHost.Create(Settings, s => s.AddSingleton(loads));
        using var second = TestHost.Create(Settings, s => s.AddSingleton(loads));
        await first.StartAsync();
        await second.StartAsync();

        var fromFirst = await QueryAsync(first, new ProductQuery(id));
        var fromSecond = await QueryAsync(second, new ProductQuery(id));

        Assert.True(fromFirst.IsSuccess);
        Assert.True(fromSecond.IsSuccess);
        Assert.Equal(new ProductDto(id, $"Product {id}"), fromSecond.Value);
        Assert.Equal(1, loads.Count);

        await first.StopAsync();
        await second.StopAsync();
    }

    [Fact]
    public async Task Failed_query_result_is_not_written_to_redis()
    {
        var loads = new ProductLoads();
        var id = -Random.Shared.Next(1, int.MaxValue);

        using var host = TestHost.Create(Settings, s => s.AddSingleton(loads));
        await host.StartAsync();

        Assert.True((await QueryAsync(host, new ProductQuery(id))).IsFailure);
        Assert.True((await QueryAsync(host, new ProductQuery(id))).IsFailure);
        Assert.Equal(2, loads.Count);

        await using var connection = await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        Assert.False(await connection.GetDatabase().KeyExistsAsync($"fk-it:product:{id}"));

        await host.StopAsync();
    }

    [Fact]
    public async Task Redis_keys_are_prefixed_with_the_application_name()
    {
        using var host = TestHost.Create(Settings);
        await host.StartAsync();

        var key = $"prefix:{Guid.NewGuid():N}";
        await host.Services.GetRequiredService<IDistributedCache>().SetStringAsync(key, "x");

        await using var connection = await StackExchange.Redis.ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        Assert.True(await connection.GetDatabase().KeyExistsAsync($"fk-it:{key}"));

        await host.StopAsync();
    }

    private static async Task<Result<ProductDto>> QueryAsync(IHost host, ProductQuery query)
    {
        using var scope = host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMessenger>().QueryAsync(query);
    }
}
