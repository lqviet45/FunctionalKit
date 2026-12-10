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
