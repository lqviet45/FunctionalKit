# From zero to running in 5 minutes

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for the template's local services, Docker.

## Option 1: a new project from the template

```bash
dotnet new install FunctionalKit.Templates
dotnet new functionalkit-api -n MyShop.Api
cd MyShop.Api
dotnet run --project MyShop.Api.AppHost   # or open MyShop.Api.sln and press F5
```

The [Aspire](https://aspire.dev) AppHost starts Postgres, Redis and RabbitMQ in containers, then the API on http://localhost:5080, then the Aspire dashboard (its URL, with a login token, is printed at startup). With `--aspire false` you get a `docker-compose.yml` instead: run `docker compose up -d`, then `dotnet run --project MyShop.Api`.

Try it:

```bash
curl -X POST http://localhost:5080/todos -H "Content-Type: application/json" -d '{"title":"Try FunctionalKit"}'
curl http://localhost:5080/todos/1        # cached for a minute, in memory and Redis
curl http://localhost:5080/health/ready   # Postgres, Redis and RabbitMQ checks
```

Open the Aspire dashboard to see the traces, metrics and logs of those requests. The startup log shows what was wired:

```text
FunctionalKit ready: cache=memory + redis, queue=rabbitmq, health checks=redis, rabbitmq, telemetry=otlp http://localhost:4317, scanned=MyShop.Api
```

The AppHost passes three connection strings (`Default`, `redis`, `rabbitmq`) to the API; that is the only configuration. [The project template](template.md) describes what is in it.

## Option 2: add it to an existing project

### 1. Install the packages

```bash
dotnet add package FunctionalKit.Hosting
dotnet add package FunctionalKit.AspNetCore   # web APIs
dotnet add package FunctionalKit.EntityFrameworkCore   # optional, for EF Core
```

### 2. Call `AddFunctionalKit()`

```csharp
using FunctionalKit.AspNetCore;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.AddFunctionalKit();
builder.Services.AddFunctionalKitAspNetCore();

var app = builder.Build();
app.UseFunctionalKit();

app.MapGet("/greet/{name}", async (string name, IMessenger messenger) =>
    (await messenger.QueryAsync(new Greet(name))).ToHttpResult());

app.Run();
```

### 3. Write a query and its handler

```csharp
using FunctionalKit.Behaviors;
using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;

public record Greet(string Name) : IQuery<Result<string>>, IValidatable, ICacheable
{
    public string CacheKey => $"greet:{Name}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(5);

    public Validation<Unit> Validate() =>
        Name.Length > 50 ? Validation<Unit>.Failure("Name is too long") : Validation<Unit>.Success(Unit.Value);
}

public class GreetHandler : IQueryHandler<Greet, Result<string>>
{
    public Task<Result<string>> HandleAsync(Greet query, CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<string>.Success($"Hello, {query.Name}!"));
}
```

There is no registration: `AddFunctionalKit()` scans your project for handlers, notification handlers, pipeline behaviors and queue consumers. `IValidatable` runs `Validate()` before the handler (an invalid request becomes a 400 ProblemDetails response), `ICacheable` caches the result.

`dotnet run` now works with no `appsettings.json` changes.

### 4. Add services when you need them

Add connection strings, in `appsettings.Development.json` locally and as environment variables in production:

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Database=app;Username=postgres;Password=postgres",
    "Redis": "localhost:6379",
    "RabbitMQ": "amqp://guest:guest@localhost:5672"
  }
}
```

- `Redis` and `RabbitMQ` are picked up by `AddFunctionalKit()` without any code.
- The database needs one line, because you choose the provider:

```csharp
builder.AddFunctionalKitDbContext<AppDbContext>((options, cs) => options.UseNpgsql(cs));
```

No servers running locally?

```bash
docker run -d -p 5432:5432 -e POSTGRES_PASSWORD=postgres postgres:17-alpine
docker run -d -p 6379:6379 redis:7-alpine
docker run -d -p 5672:5672 -p 15672:15672 rabbitmq:4-management-alpine
```

## Next steps

- [Connection strings](connection-strings.md): every name that is detected, and the formats accepted.
- [Overriding defaults](configuration.md): turn on retry, change queue concurrency, make Redis mandatory.
- [Going to production](production.md): the short checklist.
