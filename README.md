# FunctionalKit

[![NuGet Version](https://img.shields.io/nuget/v/FunctionalKit?style=flat-square&color=blue)](https://www.nuget.org/packages/FunctionalKit/)
[![NuGet Downloads](https://img.shields.io/nuget/dt/FunctionalKit?style=flat-square&color=green)](https://www.nuget.org/packages/FunctionalKit/)
[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg?style=flat-square)](https://opensource.org/licenses/Apache-2.0)
[![.NET](https://img.shields.io/badge/.NET-10.0-purple.svg?style=flat-square)](https://dotnet.microsoft.com/download)
[![CI/CD](https://img.shields.io/github/actions/workflow/status/lqviet45/FunctionalKit/ci-cd.yml?branch=main&style=flat-square&label=CI%2FCD)](https://github.com/lqviet45/FunctionalKit/actions)
[![Docs](https://img.shields.io/badge/docs-lqviet45.github.io-512bd4?style=flat-square)](https://lqviet45.github.io/FunctionalKit/)

Functional types and a **zero-config** application setup for .NET 10.

- **One line to start.** `builder.AddFunctionalKit()` wires messaging, validation, caching, a queue, health checks and OpenTelemetry. No appsettings section is required.
- **Connection strings switch infrastructure on.** Add `ConnectionStrings:Redis` and the cache uses Redis. Add `ConnectionStrings:RabbitMQ` and the queue uses RabbitMQ. No code changes.
- **Mistakes stop startup, with the fix.** A typo or a malformed connection string fails before the first request, with a message that shows the corrected value.
- **Functional core with no dependencies.** `Optional`, `Result`, `Either`, `Validation` and railway-style chaining.

📖 **Documentation: https://lqviet45.github.io/FunctionalKit/**

## New project in one command

```bash
dotnet new install FunctionalKit.Templates
dotnet new functionalkit-api -n MyShop.Api
cd MyShop.Api
dotnet run --project MyShop.Api.AppHost   # or open MyShop.Api.sln and press F5
```

With Docker running, the [Aspire](https://aspire.dev) AppHost starts Postgres, Redis and RabbitMQ, then the API on http://localhost:5080, then the Aspire dashboard with every resource's logs, traces and metrics. There is no docker-compose file and no connection string to write: the AppHost's resources are named after FunctionalKit's conventions (`Default`, `redis`, `rabbitmq`), so `AddFunctionalKit()` finds them.

The generated API has an EF Core `DbContext` on Postgres, a cached query, a validated command and a queue consumer. Options: `--HttpPort 5090`, `--FunctionalKitVersion 10.4.0`, `--aspire false` (no AppHost; a docker-compose.yml and connection strings in `appsettings.Development.json` instead).

Already have an Aspire AppHost? Reference your FunctionalKit API with names that match the conventions and it needs no other configuration:

```csharp
var db = builder.AddPostgres("postgres").AddDatabase("database");
var redis = builder.AddRedis("redis");
var rabbitmq = builder.AddRabbitMQ("rabbitmq");

builder.AddDotnetProject("api", "../MyShop.Api/MyShop.Api.csproj")
    .WithReference(db, connectionName: "Default").WaitFor(db)
    .WithReference(redis).WaitFor(redis)
    .WithReference(rabbitmq).WaitFor(rabbitmq);
```

## Add it to an existing project

```bash
dotnet add package FunctionalKit.Hosting
dotnet add package FunctionalKit.AspNetCore
```

```csharp
using FunctionalKit.AspNetCore;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.AddFunctionalKit();                     // messaging, cache, queue, health checks, OpenTelemetry
builder.Services.AddFunctionalKitAspNetCore();  // ProblemDetails and request tracing

var app = builder.Build();
app.UseFunctionalKit();                         // /health, /health/ready, /health/live

app.MapGet("/users/{id}", async (int id, IMessenger messenger) =>
    (await messenger.QueryAsync(new GetUser(id))).ToHttpResult());

app.Run();
```

Handlers, behaviors and queue consumers are found in your project automatically. With no configuration at all:

| Feature | Default | Changes when |
|---|---|---|
| Logging, validation, slow-query warnings | on | `FunctionalKit:Behaviors` |
| Query cache (`ICacheable`, `HybridCache`) | in memory | `ConnectionStrings:Redis` is set: memory + Redis. Add `FunctionalKit:Cache:Memory:Enabled=false` for Redis only |
| Queue (`IMessageBus`) | in-process | `ConnectionStrings:RabbitMQ` is set: RabbitMQ. With `FunctionalKit.Queue.Kafka` installed, `ConnectionStrings:Kafka`: Kafka |
| MongoDB | none | `FunctionalKit.MongoDB` is installed and `ConnectionStrings:MongoDB` is set: inject `IMongoDatabase` |
| JWT authentication | none | `FunctionalKit.Authentication` is installed and `FunctionalKit:Jwt:Authority` + `Audience` (or `SigningKey`) are set |
| Third-party APIs (payment, SMS, any HTTP API) | none | `FunctionalKit.Integrations` is installed: each `FunctionalKit:Integrations:{Name}` becomes an `IHttpIntegration`, each `HttpIntegration<TReq, TRes>` class is registered |
| Transactional outbox + inbox | none | `FunctionalKit.Outbox` is installed: messages sent through `IMessageBus` commit with your EF Core data |
| Database | none | `builder.AddFunctionalKitDbContext<AppDb>((o, cs) => o.UseNpgsql(cs))` reads `ConnectionStrings:Default` |
| Health checks | one per database, Redis and RabbitMQ in use | `FunctionalKit:HealthChecks` |
| OpenTelemetry | collected | `OTEL_EXPORTER_OTLP_ENDPOINT` is set: exported over OTLP |

At startup it logs what it chose:

```text
FunctionalKit ready: cache=memory + redis, queue=rabbitmq, health checks=redis, rabbitmq, telemetry=otlp http://localhost:4317
```

## Connection strings it detects

| Service | Names tried, in order | Without it |
|---|---|---|
| Redis | `Redis`, `Cache` | in-memory cache |
| RabbitMQ | `RabbitMQ`, `Queue`, `MessageBroker` | in-process queue |
| Database (EF Core) | `{ContextName}`, `{ContextName}` without `DbContext`, `Default`, `DefaultConnection`, `Database` | startup error naming the keys it tried |
| MongoDB (`FunctionalKit.MongoDB`) | `MongoDB`, `Mongo` | not registered |
| Kafka (`FunctionalKit.Queue.Kafka`) | `Kafka` | in-process or RabbitMQ queue |

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Database=app;Username=postgres;Password=postgres",
    "Redis": "localhost:6379",
    "RabbitMQ": "amqp://guest:guest@localhost:5672",
    "MongoDB": "mongodb://localhost:27017/app",
    "Kafka": "localhost:9092"
  }
}
```

MongoDB and Kafka need their package installed. There is no extra call to make: `AddFunctionalKit()` finds installed packages on its own, and if a connection string is set but its package is missing, the startup log says which package to add.

Redis also accepts `redis://` and `rediss://` URLs. Environment variables work the same way (`ConnectionStrings__Redis=...`). Details: [Connection strings](https://lqviet45.github.io/FunctionalKit/docs/connection-strings.html).

## Overriding defaults

Everything is optional. Change only what you need, in a `FunctionalKit` section, environment variables or code:

```json
{
  "FunctionalKit": {
    "Behaviors": { "EnableRetry": true, "EnableCircuitBreaker": true },
    "Queue": { "MaxConcurrency": 4, "MaxRetries": 5 },
    "RequireRedis": true,
    "RequireRabbitMq": true
  }
}
```

```bash
FunctionalKit__Behaviors__EnableRetry=true
```

```csharp
builder.AddFunctionalKit(o => o.Behaviors.EnableRetry = true);
```

Every setting: [Overriding defaults](https://lqviet45.github.io/FunctionalKit/docs/configuration.html).

## Mistakes fail fast

```text
FunctionalKit found 2 configuration problems:

1. FunctionalKit:Behaviours is not a FunctionalKit setting, so it would be ignored.
   Did you mean FunctionalKit:Behaviors?

2. ConnectionStrings:RabbitMQ = "localhost:5672" is not a valid RabbitMQ connection string: it must be an amqp:// or amqps:// URI.
   Fix: set it in appsettings.json (or appsettings.Development.json):
     "ConnectionStrings": { "RabbitMQ": "amqp://guest:guest@localhost:5672" }
   or as an environment variable: ConnectionStrings__RabbitMQ=amqp://guest:guest@localhost:5672
```

## Analyzers catch mistakes while you type

The `FunctionalKit` package ships Roslyn analyzers, so the IDE underlines misuse and `dotnet build` warns about it, with nothing to install:

| Rule | Catches |
|------|---------|
| FK001 | A `Result`, `Optional`, `Validation` or `Either` return value that is ignored (quick fix: `_ = ...`) |
| FK002 | `.Value` read without checking `IsSuccess`, `HasValue` or `IsValid` first |
| FK003 | `.Result`, `.Wait()` or `.GetAwaiter().GetResult()` on a `Task<Result<T>>` (quick fix: `await`) |
| FK004 | A typo in the `FunctionalKit` section of `appsettings*.json`, reported at build time on the line of the key |

Details: [Analyzers](https://lqviet45.github.io/FunctionalKit/guides/analyzers.html).

## Packages

| Package | What it gives you |
|---|---|
| `FunctionalKit` | `Optional`, `Result`, `Either`, `Validation`, railway helpers, JSON converters. No dependencies. |
| `FunctionalKit.Messaging` | `IMessenger`, queries, commands, notifications, pipeline behaviors |
| `FunctionalKit.EntityFrameworkCore` | Repositories returning `Optional`, unit of work, `AddFunctionalKitDbContext<T>()` |
| `FunctionalKit.AspNetCore` | `Result`/`Optional`/`Validation` to HTTP results, ProblemDetails, health endpoints |
| `FunctionalKit.Redis` | Redis as the shared second-level cache |
| `FunctionalKit.Queue` | `IMessageBus` and `IMessageConsumer<T>` with an in-process queue |
| `FunctionalKit.Queue.RabbitMQ` | RabbitMQ transport for the same `IMessageBus` |
| `FunctionalKit.Hosting` | Zero-config `builder.AddFunctionalKit()` |
| `FunctionalKit.MongoDB` | Zero-config MongoDB: `IMongoClient` + `IMongoDatabase` from `ConnectionStrings:MongoDB`, health check, tracing |
| `FunctionalKit.Queue.Kafka` | Kafka transport for `IMessageBus` from `ConnectionStrings:Kafka`, dead-letter topics, health check |
| `FunctionalKit.Authentication` | Zero-config JWT bearer auth from an authority or a signing key, plus a token issuer |
| `FunctionalKit.Outbox` | Transactional outbox + inbox for `IMessageBus` with EF Core ([guide](https://lqviet45.github.io/FunctionalKit/guides/OUTBOX.html)) |
| `FunctionalKit.Integrations` | One adapter standard for third parties: `IIntegration<TRequest, TResponse>` returning `Result`, base classes to inherit, ready-made HTTP integrations from config, retries/timeout/circuit breaker/auth/OTel ([guide](https://lqviet45.github.io/FunctionalKit/guides/integrations.html)) |
| `FunctionalKit.Templates` | `dotnet new functionalkit-api` with an Aspire AppHost |

All packages share one version (currently **10.4.0**).

## The functional core in 10 lines

```csharp
using static FunctionalKit.Core.Functional;

Optional<User> user = await users.GetByIdAsync(id);
string name = user.Map(u => u.Name).OrElse("guest");

Result<Order> order = Ok(cart).FlatMap(ValidateStock).FlatMap(ChargeCard).Map(CreateOrder);
string message = order.Match(o => $"Order {o.Id} placed", error => $"Failed: {error}");

public record CreateUser(string Email) : ICommand<Result<int>>, IValidatable
{
    public Validation<Unit> Validate() =>
        Email.Contains('@') ? Validation<Unit>.Success(Unit.Value) : Validation<Unit>.Failure("Email is invalid");
}
```

## Documentation

- [From zero to running in 5 minutes](https://lqviet45.github.io/FunctionalKit/docs/getting-started.html)
- [How zero-config works](https://lqviet45.github.io/FunctionalKit/docs/zero-config.html)
- [Health checks](https://lqviet45.github.io/FunctionalKit/docs/health-checks.html) and [OpenTelemetry](https://lqviet45.github.io/FunctionalKit/docs/opentelemetry.html)
- [Going to production](https://lqviet45.github.io/FunctionalKit/docs/production.html)
- [Core patterns](https://lqviet45.github.io/FunctionalKit/guides/core-patterns.html), [CQRS and messaging](https://lqviet45.github.io/FunctionalKit/guides/cqrs.html), [Pipeline behaviors](https://lqviet45.github.io/FunctionalKit/guides/pipeline-behaviors.html)
- [API reference](https://lqviet45.github.io/FunctionalKit/api/FunctionalKit.Core.html)
- [Upgrading from 8.x](https://lqviet45.github.io/FunctionalKit/docs/migration.html)

The pages are Markdown in [`docs/`](https://github.com/lqviet45/FunctionalKit/tree/main/docs), so they can be read on GitHub too.

## Contributing

```bash
dotnet test tests/FunctionalKit.Tests              # unit tests
dotnet test tests/FunctionalKit.Analyzers.Tests    # analyzer tests
dotnet test tests/FunctionalKit.IntegrationTests   # Redis, RabbitMQ, MongoDB and Kafka through Testcontainers (needs Docker)
dotnet test tests/FunctionalKit.Outbox.Tests       # outbox: SQLite, then Postgres + RabbitMQ through Testcontainers
dotnet test tests/FunctionalKit.Integrations.Tests # third-party integrations (fake HTTP, no Docker)
docfx docs/docfx.json --serve                      # this documentation at http://localhost:8080
```

CI/CD runs only when a pull request is merged into `main`, and a merge never publishes. To release, bump `<Version>` in `Directory.Build.props` (and the template's `FunctionalKitVersion`), merge, then run **Actions → CI/CD → Run workflow** on `main`. See [Contributing and releases](https://lqviet45.github.io/FunctionalKit/docs/contributing.html).

## License

Apache 2.0. See [LICENSE](https://github.com/lqviet45/FunctionalKit/blob/main/LICENSE).
