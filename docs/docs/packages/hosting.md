# FunctionalKit.Hosting

```bash
dotnet add package FunctionalKit.Hosting
```

The zero-config entry point. One call wires messaging, behaviors, cache, queue, health checks and OpenTelemetry from conventions, after checking the configuration.

```csharp
builder.AddFunctionalKit();
```

It works on any `IHostApplicationBuilder`: `WebApplication.CreateBuilder`, `Host.CreateApplicationBuilder` for worker services, or a test host. For code that only has an `IServiceCollection`:

```csharp
services.AddFunctionalKit(configuration);
```

## Signature

```csharp
IHostApplicationBuilder AddFunctionalKit(this IHostApplicationBuilder builder,
    Action<FunctionalKitHostingOptions>? configure = null,
    params Assembly[] assemblies);
```

- `configure` runs after the `FunctionalKit` configuration section is read.
- `assemblies` are scanned for handlers, behaviors and consumers; by default the calling assembly.

## Read more

- [How zero-config works](../zero-config.md)
- [Connection strings](../connection-strings.md)
- [Overriding defaults](../configuration.md)
- [Startup errors](../startup-errors.md)
- [Health checks](../health-checks.md)
- [OpenTelemetry](../opentelemetry.md)
