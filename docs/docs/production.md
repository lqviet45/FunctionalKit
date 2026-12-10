# Going to production

Zero-config is tuned for a laptop: anything missing falls back to memory so the app always starts. In production you usually want the opposite: fail fast if a service is missing. This page is the short checklist.

## 1. Set connection strings as environment variables

Keep secrets out of `appsettings.json`:

```bash
ConnectionStrings__Default="Host=db;Database=app;Username=app;Password=..."
ConnectionStrings__Redis="rediss://:...@cache.example.com:6380"
ConnectionStrings__RabbitMQ="amqps://app:...@mq.example.com:5671"
```

## 2. Make Redis and RabbitMQ mandatory

```bash
FunctionalKit__RequireRedis=true
FunctionalKit__RequireRabbitMq=true
```

Without them, a missing or mistyped variable would start the app on the in-memory cache and in-process queue, which do not share state between instances and lose queued messages on restart. With them, startup fails with the name of the missing setting. FunctionalKit also logs a warning when it runs an in-process queue in the `Production` environment.

## 3. Wire the health probes

Use `/health/live` for liveness and `/health/ready` for readiness. See [Health checks](health-checks.md).

## 4. Export telemetry

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=https://otlp.example.com:4317
OTEL_EXPORTER_OTLP_HEADERS="api-key=..."
OTEL_SERVICE_NAME=orders-api
OTEL_RESOURCE_ATTRIBUTES=deployment.environment=production
```

## 5. Use migrations

The template creates tables with `EnsureCreated` in Development only. Generate EF Core migrations and apply them as a deployment step.

## 6. Check the startup log

The `FunctionalKit ready: ...` line should say `cache=memory + redis`, `queue=rabbitmq` and `telemetry=otlp ...`. If it does not, a setting did not reach the app.
