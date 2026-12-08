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
docker compose up -d   # Postgres, Redis, RabbitMQ, telemetry dashboard
dotnet run             # http://localhost:5080
```

The generated API has an EF Core `DbContext` on Postgres, a cached query, a validated command and a queue consumer. Its only configuration is three connection strings.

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
| Query cache (`ICacheable`) | in memory | `ConnectionStrings:Redis` is set: memory + Redis |
| Queue (`IMessageBus`) | in-process | `ConnectionStrings:RabbitMQ` is set: RabbitMQ |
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

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Database=app;Username=postgres;Password=postgres",
    "Redis": "localhost:6379",
    "RabbitMQ": "amqp://guest:guest@localhost:5672"
  }
}
```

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
| `FunctionalKit.Templates` | `dotnet new functionalkit-api` |

All packages share one version (currently **10.1.1**).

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
dotnet test tests/FunctionalKit.IntegrationTests   # Redis and RabbitMQ through Testcontainers (needs Docker)
docfx docs/docfx.json --serve                      # this documentation at http://localhost:8080
```

CI/CD runs only when a pull request is merged into `main`. Releases are published to NuGet when `<Version>` in `Directory.Build.props` is bumped. See [Contributing and releases](https://lqviet45.github.io/FunctionalKit/docs/contributing.html).

## License

Apache 2.0. See [LICENSE](https://github.com/lqviet45/FunctionalKit/blob/main/LICENSE).
