# Overriding defaults

Nothing on this page is required. Every setting has a default that runs a new project; change only what you need.

## Three ways to set a value

**appsettings.json**, in a `FunctionalKit` section:

```json
{
  "FunctionalKit": {
    "Behaviors": { "EnableRetry": true, "MaxRetries": 5 }
  }
}
```

**Environment variables**, with `__` between levels. Handy for Docker, Kubernetes and CI:

```bash
FunctionalKit__Behaviors__EnableRetry=true
FunctionalKit__Behaviors__MaxRetries=5
```

**Code**, which runs after the configuration is read, so it wins:

```csharp
builder.AddFunctionalKit(options =>
{
    options.Behaviors.EnableRetry = true;
    options.Behaviors.MaxRetries = 5;
});
```

Every source is checked the same way: an unknown key or a bad value stops startup with a fix-it message ([Startup errors](startup-errors.md)).

## All settings

### Top level

| Setting | Default | Meaning |
|---|---|---|
| `EnableQueue` | `true` | Register `IMessageBus` and the queue consumers |
| `UseRedisWhenConfigured` | `true` | Use Redis when a Redis connection string is set |
| `UseRabbitMqWhenConfigured` | `true` | Use RabbitMQ when a RabbitMQ connection string is set |
| `RequireRedis` | `false` | Fail at startup when no Redis connection string is found |
| `RequireRabbitMq` | `false` | Fail at startup when no RabbitMQ connection string is found |
| `RedisInstanceName` | application name + `:` | Prefix for Redis keys, so several apps can share one Redis |

### `Behaviors`

| Setting | Default | Meaning |
|---|---|---|
| `EnableLogging` | `true` | Log each query and command |
| `EnableValidation` | `true` | Run `IValidatable` / `IAsyncValidatable` before the handler |
| `EnableCaching` | `true` | Cache `ICacheable` query results |
| `EnablePerformanceMonitoring` | `true` | Warn about slow queries |
| `SlowQueryThresholdMs` | `500` | What counts as slow, in milliseconds |
| `EnableRetry` | `false` | Retry failed queries |
| `MaxRetries` | `3` | Attempts after the first one |
| `RetryDelay` | `00:00:01` | Delay before a retry |
| `EnableCircuitBreaker` | `false` | Stop calling a query that keeps failing |
| `CircuitBreaker:FailureThreshold` | `5` | Failures before the circuit opens |
| `CircuitBreaker:CircuitOpenDuration` | `00:01:00` | How long it stays open |
| `BehaviorOrder:*` | Logging 1, PerformanceMonitoring 2, Validation 3, Caching 4, Retry 5, CircuitBreaker 6 | Order of the behaviors, lowest first |

### `Queue`

| Setting | Default | Meaning |
|---|---|---|
| `MaxRetries` | `3` | Times a failing consumer is retried before the message is given up |
| `RetryDelay` | `00:00:01` | Delay before the first retry; later retries wait longer |
| `MaxConcurrency` | `1` | Messages processed at the same time by the in-process queue |
| `PrefetchCount` | `10` | Messages a RabbitMQ consumer may hold unacknowledged |

### `Cache`

The cache is `HybridCache`: a level in the memory of each app instance (L1) and Redis (L2) once a Redis connection string is set.

| Setting | Default | Meaning |
|---|---|---|
| `Memory:Enabled` | `true` | Keep a copy in memory. `false` reads and writes Redis only, so deleting a key in Redis takes effect on every instance at once. Without Redis the memory level stays on and a warning is logged |
| `Memory:Expiration` | none (the entry's duration) | Longest time an entry stays in memory, for example `00:00:30`; Redis keeps it for its full duration |

```json
{
  "ConnectionStrings": { "Redis": "localhost:6379" },
  "FunctionalKit": { "Cache": { "Memory": { "Enabled": false } } }
}
```

These settings also become HybridCache's default entry options, so they apply when you inject `HybridCache` yourself and call it without your own `HybridCacheEntryOptions`.

### `HealthChecks`

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Register checks and serve the endpoints |
| `Path` | `/health` | Base path of the endpoints |

### `OpenTelemetry`

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Collect traces, metrics and logs |
| `ServiceName` | `OTEL_SERVICE_NAME`, else the application name | Service name in telemetry |
| `OtlpEndpoint` | `OTEL_EXPORTER_OTLP_ENDPOINT` | Where to export; nothing is exported without one |

Durations use the .NET `TimeSpan` format: `hh:mm:ss`, or `d.hh:mm:ss`.

## Common recipes

**Retry flaky queries and protect a slow dependency:**

```json
{
  "FunctionalKit": {
    "Behaviors": {
      "EnableRetry": true,
      "EnableCircuitBreaker": true,
      "CircuitBreaker": { "FailureThreshold": 10, "CircuitOpenDuration": "00:00:30" }
    }
  }
}
```

**Process queue messages in parallel and retry more:**

```json
{ "FunctionalKit": { "Queue": { "MaxConcurrency": 8, "MaxRetries": 5, "PrefetchCount": 32 } } }
```

**Different settings per environment:** put them in `appsettings.Production.json`, or set environment variables in the deployment only.

**No queue at all** (a read-only API, say): `"EnableQueue": false`.

**Health checks on another path:** `"HealthChecks": { "Path": "/_status" }` serves `/_status`, `/_status/ready` and `/_status/live`.

## Using parts without `AddFunctionalKit()`

Each package also has its own registration method, for projects that want explicit wiring:

```csharp
builder.Services.AddFunctionalKit(options =>        // FunctionalKit.Messaging
{
    options.EnableCaching = true;
    options.EnableRetry = true;
}, typeof(Program).Assembly);

builder.Services.AddFunctionalKitRedis("localhost:6379");                        // FunctionalKit.Redis
builder.Services.AddFunctionalKitQueue(typeof(Program).Assembly);                 // FunctionalKit.Queue
builder.Services.AddFunctionalKitRabbitMq("amqp://guest:guest@localhost:5672");   // FunctionalKit.Queue.RabbitMQ
```

With this style there is no configuration check, health checks or OpenTelemetry setup; those come from `FunctionalKit.Hosting`.
