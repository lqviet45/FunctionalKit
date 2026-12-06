# FunctionalKitApi

An ASP.NET Core API built on [FunctionalKit](https://github.com/lqviet45/FunctionalKit).

## Run it

```bash
docker compose up -d   # Postgres, Redis and RabbitMQ
dotnet run             # http://localhost:5080
```

```bash
curl -X POST http://localhost:5080/todos -H "Content-Type: application/json" -d '{"title":"Try FunctionalKit"}'
curl http://localhost:5080/todos/1
```

The startup log says what FunctionalKit picked, for example
`FunctionalKit ready: cache=memory + redis, queue=rabbitmq`.

## What is configured, and where

Everything comes from `ConnectionStrings` in `appsettings.Development.json` (or environment variables
such as `ConnectionStrings__Redis`):

| Connection string | Used for | Without it |
|---|---|---|
| `Default` | Postgres via EF Core (`AppDbContext`) | startup error naming the keys it tried |
| `Redis` | shared second-level cache for `ICacheable` queries | memory cache only |
| `RabbitMQ` | `IMessageBus` and `IMessageConsumer<T>` | in-process queue |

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
- `docker-compose.yml`: local infrastructure. RabbitMQ's UI is at http://localhost:15672 (guest / guest).

Tables are created on first run in Development with `EnsureCreated`. Move to EF Core migrations before production.
