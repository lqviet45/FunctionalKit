# Packages

FunctionalKit is split into small packages so that a project only depends on what it uses. All packages share one version number and target .NET 10.

| Package | What it gives you | Depends on |
|---|---|---|
| [`FunctionalKit`](core.md) | `Optional`, `Result`, `Either`, `Validation`, railway helpers, JSON converters | nothing |
| [`FunctionalKit.Messaging`](messaging.md) | `IMessenger`, queries, commands, notifications, pipeline behaviors | Core, DI and logging abstractions, HybridCache |
| [`FunctionalKit.EntityFrameworkCore`](entity-framework-core.md) | Repositories that return `Optional`, unit of work, `AddFunctionalKitDbContext<T>()` | Core, EF Core 10 |
| [`FunctionalKit.AspNetCore`](aspnetcore.md) | `Result`/`Optional`/`Validation` to HTTP results, ProblemDetails, health endpoints | Core, Messaging, ASP.NET Core |
| [`FunctionalKit.Redis`](redis.md) | Redis as the shared second-level cache | StackExchange.Redis cache |
| [`FunctionalKit.Queue`](queue.md) | `IMessageBus` and `IMessageConsumer<T>` with an in-process queue | Hosting abstractions |
| [`FunctionalKit.Queue.RabbitMQ`](queue.md#rabbitmq) | RabbitMQ transport for the same `IMessageBus` | Queue, RabbitMQ.Client |
| [`FunctionalKit.Hosting`](hosting.md) | Zero-config `builder.AddFunctionalKit()` that wires the above by convention | Messaging, Redis, Queue, RabbitMQ, OpenTelemetry |
| `FunctionalKit.MongoDB` | Zero-config MongoDB: `IMongoClient` + `IMongoDatabase` from `ConnectionStrings:MongoDB`, health check, tracing | Hosting, MongoDB.Driver |
| `FunctionalKit.Queue.Kafka` | Kafka transport for `IMessageBus` from `ConnectionStrings:Kafka`, dead-letter topics, health check | Hosting, Confluent.Kafka |
| `FunctionalKit.Authentication` | Zero-config JWT bearer auth from an authority or a signing key, plus a token issuer | Hosting, JwtBearer |
| [`FunctionalKit.Outbox`](../../guides/OUTBOX.md) | Transactional outbox + inbox for `IMessageBus` with EF Core | Hosting, EF Core |
| [`FunctionalKit.Integrations`](../../guides/integrations.md) | Third-party adapter standard: `IIntegration<TRequest, TResponse>` returning `Result`, inherit or configure, retries, circuit breaker, auth, OTel | Hosting, Microsoft.Extensions.Http, Polly.Core |
| [`FunctionalKit.Templates`](../template.md) | `dotnet new functionalkit-api` with an Aspire AppHost | template package |

## Which ones to install

| Project | Packages |
|---|---|
| Web API, everything wired for you | `FunctionalKit.Hosting`, `FunctionalKit.AspNetCore`, plus `FunctionalKit.EntityFrameworkCore` for a database |
| Worker service or console host | `FunctionalKit.Hosting` |
| Class library with business logic | `FunctionalKit` (and `FunctionalKit.Messaging` if it holds handlers) |
| Just the functional types | `FunctionalKit` |

`FunctionalKit.Hosting` brings in Messaging, Redis, Queue and Queue.RabbitMQ, so they do not need to be added separately.
