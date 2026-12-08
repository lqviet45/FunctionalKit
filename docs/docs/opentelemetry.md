# OpenTelemetry

Traces, metrics and logs are collected by default. They are exported as soon as an OTLP endpoint is set, which is the protocol Aspire, Grafana, Jaeger, Honeycomb, Datadog, New Relic and most collectors accept.

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317
OTEL_SERVICE_NAME=orders-api   # optional, defaults to the application name
```

## What is collected

| Signal | Sources |
|---|---|
| Traces | incoming requests (with `AddFunctionalKitAspNetCore()`), `HttpClient`, RabbitMQ, Npgsql, and FunctionalKit itself: one span per query, command, notification and consumed message (`query GetUser`, `consume OrderPlaced`) |
| Metrics | ASP.NET Core, Kestrel, routing, `HttpClient`, DNS, the .NET runtime, EF Core, Npgsql, FunctionalKit |
| Logs | every `ILogger` log, with scopes and formatted messages |

Health check requests are not traced.

## A local dashboard

The Aspire dashboard is a single container and needs no account:

```bash
docker run -d -p 18888:18888 -p 4317:18889 -e ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true \
  mcr.microsoft.com/dotnet/aspire-dashboard:13
```

Set `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317` and open http://localhost:18888. The project template does this already.

## Standard variables

All standard `OTEL_*` environment variables apply, for example:

| Variable | Use |
|---|---|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Collector address |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | `grpc` (default) or `http/protobuf` (then usually port 4318) |
| `OTEL_EXPORTER_OTLP_HEADERS` | API keys for hosted backends, for example `x-honeycomb-team=...` |
| `OTEL_SERVICE_NAME` | Service name |
| `OTEL_RESOURCE_ATTRIBUTES` | Extra attributes, for example `deployment.environment=prod` |
| `OTEL_SDK_DISABLED` | `true` turns telemetry off |

## Settings

```json
{
  "FunctionalKit": {
    "OpenTelemetry": { "Enabled": true, "ServiceName": "orders-api", "OtlpEndpoint": "http://collector:4317" }
  }
}
```

`OtlpEndpoint` in this section wins over `OTEL_EXPORTER_OTLP_ENDPOINT`. An endpoint that is not an `http://` or `https://` URL is reported at startup.

## Adding your own sources

```csharp
builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddSource("MyApp"));
builder.Services.ConfigureOpenTelemetryMeterProvider(m => m.AddMeter("MyApp"));
```

FunctionalKit already calls `UseOtlpExporter()` when an endpoint is set, so do not add `AddOtlpExporter()` on top: the data would be exported twice.
