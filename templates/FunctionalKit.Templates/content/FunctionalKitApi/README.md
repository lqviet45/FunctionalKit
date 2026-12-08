# FunctionalKitApi

An ASP.NET Core API built on [FunctionalKit](https://github.com/lqviet45/FunctionalKit). Documentation: https://lqviet45.github.io/FunctionalKit/

## Run it

```bash
docker compose up -d   # Postgres, Redis, RabbitMQ and a telemetry dashboard
dotnet run             # http://localhost:5080
```

```bash
curl -X POST http://localhost:5080/todos -H "Content-Type: application/json" -d '{"title":"Try FunctionalKit"}'
curl http://localhost:5080/todos/1
curl http://localhost:5080/health/ready   # Postgres, Redis and RabbitMQ checks
```

Traces, metrics and logs show up in the dashboard at http://localhost:18888.

The startup log says what FunctionalKit picked, for example
`FunctionalKit ready: cache=memory + redis, queue=rabbitmq, health checks=redis, rabbitmq, telemetry=otlp http://localhost:4317`.
If a setting is missing or malformed, startup stops with a message that names it and shows how to fix it.

## What is configured, and where

Everything comes from `ConnectionStrings` in `appsettings.Development.json` (or environment variables
such as `ConnectionStrings__Redis`):

| Connection string | Used for | Without it |
|---|---|---|
| `Default` | Postgres via EF Core (`AppDbContext`) | startup error naming the keys it tried |
| `Redis` | shared second-level cache for `ICacheable` queries | memory cache only |
| `RabbitMQ` | `IMessageBus` and `IMessageConsumer<T>` | in-process queue |

`OTEL_EXPORTER_OTLP_ENDPOINT` sends telemetry to an OpenTelemetry collector (the dashboard in docker-compose
locally). Without it telemetry is still collected but not exported.

## Health checks

| Endpoint | Checks | Use for |
|---|---|---|
| `/health/live` | none, answers while the process runs | liveness probe |
| `/health/ready` | Postgres, Redis, RabbitMQ | readiness probe |
| `/health` | all of them | humans |

## Production

Set the connection strings as environment variables. To make startup fail when Redis or RabbitMQ is missing
instead of falling back to memory, add `FunctionalKit__RequireRedis=true` and `FunctionalKit__RequireRabbitMq=true`.

Optional tuning goes in a `FunctionalKit` section, for example:

```json
{
  "FunctionalKit": {
    "Behaviors": { "EnableRetry": true },
    "Queue": { "MaxRetries": 5 }
  }
}
```

## Layout

- `Program.cs`: `AddFunctionalKit()`, the DbContext and the endpoints.
- `Todos/`: entity, queries, commands, a queue message and its consumer.
- `docker-compose.yml`: local infrastructure. RabbitMQ's UI is at http://localhost:15672 (guest / guest),
  the telemetry dashboard at http://localhost:18888.

Tables are created on first run in Development with `EnsureCreated`. Move to EF Core migrations before production.
