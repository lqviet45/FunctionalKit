# FunctionalKitApi

An ASP.NET Core API built on [FunctionalKit](https://github.com/lqviet45/FunctionalKit). Documentation: https://lqviet45.github.io/FunctionalKit/

## Run it

<!--#if (aspire) -->
Docker (or Podman) must be running. Then open `FunctionalKitApi.sln` and press **F5**: the startup project is
`FunctionalKitApi.AppHost`, an [Aspire](https://aspire.dev) AppHost. It starts Postgres, Redis and RabbitMQ in
containers, waits until they are ready, starts the API and opens the Aspire dashboard. No docker-compose, no
connection strings to write.

From a terminal:

```bash
dotnet run --project FunctionalKitApi.AppHost   # or: aspire run
```

The dashboard (its URL, with a login token, is printed at startup) shows every resource with its logs, plus
the API's traces and metrics. RabbitMQ's management UI is linked from the `rabbitmq` resource.

The API keeps its own port, so with the AppHost running:
<!--#else -->
```bash
docker compose up -d                   # Postgres, Redis, RabbitMQ and a telemetry dashboard
dotnet run --project FunctionalKitApi  # http://localhost:5080
```
<!--#endif -->

```bash
curl -X POST http://localhost:5080/todos -H "Content-Type: application/json" -d '{"title":"Try FunctionalKit"}'
curl http://localhost:5080/todos/1
curl http://localhost:5080/health/ready   # Postgres, Redis and RabbitMQ checks
```

<!--#if (!aspire) -->
Traces, metrics and logs show up in the dashboard at http://localhost:18888.

<!--#endif -->
The startup log says what FunctionalKit picked, for example
`FunctionalKit ready: cache=memory + redis, queue=rabbitmq, health checks=redis, rabbitmq, telemetry=otlp http://localhost:4317`.
If a setting is missing or malformed, startup stops with a message that names it and shows how to fix it.

## What is configured, and where

FunctionalKit reads everything from `ConnectionStrings` by convention:

| Connection string | Used for | Without it |
|---|---|---|
| `Default` | Postgres via EF Core (`AppDbContext`) | startup error naming the keys it tried |
| `Redis` | shared second-level cache for `ICacheable` queries | memory cache only |
| `RabbitMQ` | `IMessageBus` and `IMessageConsumer<T>` | in-process queue |

<!--#if (aspire) -->
Locally the AppHost (`FunctionalKitApi.AppHost/AppHost.cs`) sets them as environment variables: its resources
are named after these conventions (`WithReference(database, connectionName: "Default")`, `redis`, `rabbitmq`),
and it points `OTEL_EXPORTER_OTLP_ENDPOINT` at the dashboard. To add another service, add it to `AppHost.cs`
with a matching name, for example `builder.AddMongoDB("mongodb")` from the `Aspire.Hosting.MongoDB` package.

To run the API without the AppHost, put the connection strings in `FunctionalKitApi/appsettings.Development.json`.
<!--#else -->
Locally they are in `FunctionalKitApi/appsettings.Development.json`, pointing at docker-compose.
`OTEL_EXPORTER_OTLP_ENDPOINT` sends telemetry to an OpenTelemetry collector (the dashboard in docker-compose
locally). Without it telemetry is still collected but not exported.
<!--#endif -->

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

- `FunctionalKitApi/Program.cs`: `AddFunctionalKit()`, the DbContext and the endpoints.
- `FunctionalKitApi/Todos/`: entity, queries, commands, a queue message and its consumer.
<!--#if (aspire) -->
- `FunctionalKitApi.AppHost/AppHost.cs`: local infrastructure (Postgres with a data volume, Redis, RabbitMQ) and the API.
<!--#else -->
- `docker-compose.yml`: local infrastructure. RabbitMQ's UI is at http://localhost:15672 (guest / guest),
  the telemetry dashboard at http://localhost:18888.
<!--#endif -->

Tables are created on first run in Development with `EnsureCreated`. Move to EF Core migrations before production.
