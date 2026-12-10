# How zero-config works

`builder.AddFunctionalKit()` (package `FunctionalKit.Hosting`) reads your configuration, checks it, and registers everything it finds a use for. It follows four rules.

## 1. Every feature has a working default

With an empty `appsettings.json`:

| Feature | Default | Changes when |
|---|---|---|
| Messaging (`IMessenger`) | handlers, notification handlers and pipeline behaviors found in your project | always on |
| Pipeline behaviors | logging, validation, caching and slow-query warnings on; retry and circuit breaker off | `FunctionalKit:Behaviors` |
| Query cache (`ICacheable`) | in memory (`HybridCache`) | `ConnectionStrings:Redis` is set: memory plus Redis. `FunctionalKit:Cache:Memory:Enabled=false`: Redis only |
| Queue (`IMessageBus`, `IMessageConsumer<T>`) | in-process | `ConnectionStrings:RabbitMQ` is set: RabbitMQ |
| Database (EF Core) | none | `builder.AddFunctionalKitDbContext<T>(...)` reads `ConnectionStrings:Default` |
| Health checks | on, one per database, Redis and RabbitMQ in use | served by `app.UseFunctionalKit()` |
| OpenTelemetry | traces, metrics and logs collected | `OTEL_EXPORTER_OTLP_ENDPOINT` is set: exported over OTLP |
| Configuration check | on | always on |

## 2. Connection strings switch infrastructure on

FunctionalKit looks for well-known connection string names. The first one with a value wins. The full list, with accepted formats, is on [Connection strings](connection-strings.md).

Because they are ordinary connection strings, they can come from any .NET configuration source: `appsettings.json`, `appsettings.{Environment}.json`, user secrets, environment variables (`ConnectionStrings__Redis=...`), Azure App Configuration, Kubernetes secrets mounted as variables, and so on.

Removing a connection string switches back to the in-memory version. Your code does not change, since it only ever depends on `IMessenger`, `IMessageBus` and the cache abstractions.

## 3. Everything can be overridden in one place

All settings live in one `FunctionalKit` section, or the matching environment variables (`FunctionalKit__Behaviors__EnableRetry=true`), or a code delegate:

```csharp
builder.AddFunctionalKit(options => options.Behaviors.EnableRetry = true);
```

The section is read first, then the delegate runs. See [Overriding defaults](configuration.md) for every setting.

## 4. Mistakes are reported before the app starts

Before registering anything, `AddFunctionalKit()` checks the `FunctionalKit` section and the connection strings it is about to use. Unknown keys (usually typos, which .NET would ignore silently), values of the wrong type and malformed connection strings all throw a `FunctionalKitConfigurationException` that lists every problem with its fix. See [Startup errors](startup-errors.md).

## What was chosen

At startup FunctionalKit logs one line:

```text
FunctionalKit ready: cache=memory + redis, queue=rabbitmq, health checks=redis, rabbitmq, telemetry=otlp http://localhost:4317, scanned=MyShop.Api
```

The same information is available from dependency injection as `FunctionalKitSetup`, for example to show it on an admin page:

```csharp
app.MapGet("/admin/setup", (FunctionalKitSetup setup) => setup);
```

In the `Production` environment, an in-process queue also logs a warning, since queued messages are lost when the app stops.

## Which assemblies are scanned

By default, the assembly that calls `AddFunctionalKit()`. When handlers live in other projects, pass them:

```csharp
builder.AddFunctionalKit(configure: null, typeof(Program).Assembly, typeof(CreateOrderHandler).Assembly);
```
