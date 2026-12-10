---
_layout: landing
---

<div class="fk-hero">

# FunctionalKit

<p class="lead">Functional types and a zero-config application setup for .NET 10. One line wires messaging, caching, a queue, health checks and OpenTelemetry. Add a connection string and Redis, RabbitMQ or your database is used, with no other configuration.</p>

[Get started in 5 minutes](docs/getting-started.md) · [Connection strings it detects](docs/connection-strings.md) · [API reference](api/FunctionalKit.Core.yml)

</div>

```bash
dotnet new install FunctionalKit.Templates
dotnet new functionalkit-api -n MyShop.Api
cd MyShop.Api && dotnet run --project MyShop.Api.AppHost   # Aspire starts Postgres, Redis and RabbitMQ
```

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddFunctionalKit();                     // messaging, cache, queue, health checks, OpenTelemetry
builder.Services.AddFunctionalKitAspNetCore();  // ProblemDetails and request tracing

var app = builder.Build();
app.UseFunctionalKit();                         // /health, /health/ready, /health/live
app.Run();
```

<div class="fk-cards">
<div>

### Zero config to start

No appsettings section is needed. Handlers and consumers are found in your project, caching and the queue run in memory, and the app starts.

[How zero-config works](docs/zero-config.md)

</div>
<div>

### Infrastructure by connection string

`ConnectionStrings:Redis` turns on the Redis cache, `ConnectionStrings:RabbitMQ` the RabbitMQ queue, `ConnectionStrings:Default` your database.

[Connection strings](docs/connection-strings.md)

</div>
<div>

### Mistakes stop startup, with the fix

A typo in a setting or a malformed connection string fails at startup with a message that names it and shows the corrected value.

[Startup errors](docs/startup-errors.md)

</div>
<div>

### Ready for production

Health checks for every backing service, OpenTelemetry traces, metrics and logs, and switches that make Redis or RabbitMQ mandatory.

[Going to production](docs/production.md)

</div>
<div>

### Functional core, no dependencies

`Optional`, `Result`, `Either` and `Validation`, railway-style chaining and JSON converters, in a package with no dependencies.

[Core package](docs/packages/core.md)

</div>
<div>

### Install only what you use

Eight small packages share one version. Use the whole set through `FunctionalKit.Hosting`, or just the pieces you need.

[Packages](docs/packages/index.md)

</div>
</div>
