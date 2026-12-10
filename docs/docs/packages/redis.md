# FunctionalKit.Redis

```bash
dotnet add package FunctionalKit.Redis
```

Registers Redis as the distributed cache. FunctionalKit's query cache (`HybridCache`) uses it as a second level automatically: a cached query is served from memory first, then Redis, so every instance of the app shares results.

## With FunctionalKit.Hosting

Nothing to call. Set `ConnectionStrings:Redis` (or `Cache`) and `AddFunctionalKit()` registers it, with a health check. Keys are prefixed with the application name; change it with `FunctionalKit:RedisInstanceName`.

## On its own

```csharp
builder.Services.AddFunctionalKitRedis("localhost:6379", instanceName: "orders:");
// or, only if a connection string is configured:
builder.Services.TryAddFunctionalKitRedis(builder.Configuration);
```

Accepted formats, including `redis://` and `rediss://` URLs, are listed on [Connection strings](../connection-strings.md#redis).

## Caching a query

```csharp
public record GetProduct(int Id) : IQuery<Result<ProductDto>>, ICacheable
{
    public string CacheKey => $"product:{Id}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(10);
}
```

Failed results are not cached.

## Who does what

| Piece | Package |
|---|---|
| `HybridCache`, the `ICacheable` behavior, cache settings (`FunctionalKitCacheOptions`) | `FunctionalKit.Messaging` |
| Redis as HybridCache's second level (`IDistributedCache`), `redis://` URLs | `FunctionalKit.Redis` |
| Reading `ConnectionStrings:Redis` and `FunctionalKit:Cache`, health check | `FunctionalKit.Hosting` |

## Redis only (memory off)

By default an entry is kept both in the memory of each instance (L1) and in Redis (L2). An instance keeps serving its copy from memory until that copy expires, even after the key was deleted from Redis. To keep one copy only, in Redis:

```json
{ "FunctionalKit": { "Cache": { "Memory": { "Enabled": false } } } }
```

Or keep memory but cap how long it holds an entry: `"Memory": { "Expiration": "00:00:30" }`. See [Configuration](../configuration.md#cache). Without Hosting:

```csharp
builder.Services.AddFunctionalKitRedis("localhost:6379");
builder.Services.AddFunctionalKitCaching(cache => cache.Memory.Enabled = false);
```

The settings apply to `HybridCache` injected in your own code too (calls without their own entry options).
