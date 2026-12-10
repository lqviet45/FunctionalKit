# FunctionalKit

[![NuGet Version](https://img.shields.io/nuget/v/FunctionalKit?style=flat-square&color=blue)](https://www.nuget.org/packages/FunctionalKit/)
[![NuGet Downloads](https://img.shields.io/nuget/dt/FunctionalKit?style=flat-square&color=green)](https://www.nuget.org/packages/FunctionalKit/)
[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg?style=flat-square)](https://opensource.org/licenses/Apache-2.0)
[![.NET](https://img.shields.io/badge/.NET-10.0-purple.svg?style=flat-square)](https://dotnet.microsoft.com/download)
[![Build Status](https://img.shields.io/github/actions/workflow/status/lqviet45/FunctionalKit/ci.yml?branch=main&style=flat-square)](https://github.com/lqviet45/FunctionalKit/actions)

A **functional programming toolkit** for .NET 10, split into small NuGet packages so you only install what you use. The core gives you **Optional**, **Result**, **Either** and **Validation** with no dependencies at all. On top of it sit a CQRS **messaging** pipeline, **EF Core** repositories, **ASP.NET Core** result mapping, and a **zero-config** host setup that wires cache, Redis and queues from conventions instead of pages of appsettings.

## 🚀 Why Choose FunctionalKit?

✨ **Zero config to start** - `builder.AddFunctionalKit()` and you have messaging, validation, caching and a queue  
🔌 **Turns on infrastructure by connection string** - add `ConnectionStrings:Redis` or `ConnectionStrings:RabbitMQ` and it is used, no code change  
🪶 **Pay for what you use** - the core package has zero dependencies; EF Core, Redis and RabbitMQ live in their own packages  
🛡️ **Type Safety** - Eliminate null reference exceptions with Optional and Result  
🚄 **Railway Programming** - Chain operations elegantly with built-in failure handling  
📨 **Clean CQRS** - Messaging with pipeline behaviors (logging, validation, caching, retry, circuit breaker)

## 📦 Packages

| Package | What it gives you | Depends on |
|---|---|---|
| `FunctionalKit` | Optional, Result, Either, Validation, Railway, Pipe, extensions, JSON converters | nothing |
| `FunctionalKit.Messaging` | `IMessenger`, queries, commands, notifications, pipeline behaviors | Core, DI/Logging abstractions, HybridCache |
| `FunctionalKit.EntityFrameworkCore` | Optional-returning repositories, unit of work, `AddFunctionalKitDbContext<T>()` | Core, EF Core 10 |
| `FunctionalKit.AspNetCore` | `Result`/`Optional`/`Validation` → HTTP results, ProblemDetails for validation errors | Core, Messaging, ASP.NET Core |
| `FunctionalKit.Redis` | Redis as the shared second-level cache | StackExchange Redis cache |
| `FunctionalKit.Queue` | `IMessageBus` + `IMessageConsumer<T>` with an in-process queue | Hosting abstractions |
| `FunctionalKit.Queue.RabbitMQ` | RabbitMQ transport for the same `IMessageBus` | Queue, RabbitMQ.Client |
| `FunctionalKit.Hosting` | **Zero-config** `builder.AddFunctionalKit()` that wires all of the above by convention | Messaging, Redis, Queue, RabbitMQ |
| `FunctionalKit.MongoDB` | Zero-config MongoDB: `IMongoClient` + `IMongoDatabase` from `ConnectionStrings:MongoDB`, health check, tracing | Hosting, MongoDB.Driver |
| `FunctionalKit.Queue.Kafka` | Kafka transport for `IMessageBus` from `ConnectionStrings:Kafka`, dead-letter topics, health check | Hosting, Confluent.Kafka |
| `FunctionalKit.Authentication` | Zero-config JWT bearer auth from an authority or a signing key, plus a token issuer | Hosting, JwtBearer |
| `FunctionalKit.Integrations` | One adapter standard for third parties (payment, SMS, email, any API): `IIntegration<TRequest, TResponse>` returning `Result`, base classes to inherit, ready-made HTTP integrations from config; retries, timeout, circuit breaker, auth, OTel built in | Hosting, Microsoft.Extensions.Http, Polly.Core |
| `FunctionalKit.Templates` | `dotnet new functionalkit-api`: a ready-to-run API with Postgres, Redis, RabbitMQ and docker-compose | template package |

Every package shares one version number (currently **10.2.0**, for .NET 10).

## 🧱 New project in one command

```bash
dotnet new install FunctionalKit.Templates
dotnet new functionalkit-api -n MyShop.Api
cd MyShop.Api
docker compose up -d   # Postgres, Redis, RabbitMQ, telemetry dashboard
dotnet run             # http://localhost:5080
```

The generated API already calls `AddFunctionalKit()`, has an EF Core `DbContext` on Postgres, a cached query,
a validated command and a RabbitMQ consumer. Its only configuration is three connection strings in
`appsettings.Development.json`. Options: `--HttpPort 5090`, `--FunctionalKitVersion 10.1.1`.

## ⚡ Quick Start (zero config)

```bash
dotnet add package FunctionalKit.Hosting
dotnet add package FunctionalKit.AspNetCore   # for web APIs
```

```csharp
using FunctionalKit.AspNetCore;
using FunctionalKit.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.AddFunctionalKit();                       // messaging + behaviors + cache + queue
builder.Services.AddFunctionalKitAspNetCore();   // ProblemDetails for validation errors

var app = builder.Build();
app.UseFunctionalKit();

app.MapGet("/users/{id}", async (int id, IMessenger messenger) =>
    (await messenger.QueryAsync(new GetUser(id))).ToHttpResult());

app.Run();
```

That is the whole setup. Handlers, notification handlers, custom behaviors and queue consumers are found in your project automatically. With **no configuration at all** you get:

| Feature | Default | How to switch it on/up |
|---|---|---|
| Logging, validation, slow-query warnings | on | `FunctionalKit:Behaviors` section |
| Query caching (`ICacheable`) | in memory | add `ConnectionStrings:Redis` → memory + Redis |
| Queue (`IMessageBus`) | in-process | add `ConnectionStrings:RabbitMQ` → RabbitMQ, or install `FunctionalKit.Queue.Kafka` and add `ConnectionStrings:Kafka` → Kafka |
| MongoDB | - | install `FunctionalKit.MongoDB`, add `ConnectionStrings:MongoDB` → inject `IMongoDatabase` |
| JWT authentication | - | install `FunctionalKit.Authentication`, set `FunctionalKit:Jwt:Authority` + `Audience` (or `SigningKey`) |
| Third-party APIs | - | install `FunctionalKit.Integrations`, add `FunctionalKit:Integrations:{Name}:BaseUrl` → inject `[FromKeyedServices("{Name}")] IHttpIntegration`, or inherit `HttpIntegration<TReq, TRes>` |
| Retry, circuit breaker | off | `FunctionalKit:Behaviors:EnableRetry = true` |
| Database | - | `builder.AddFunctionalKitDbContext<AppDb>((o, cs) => o.UseNpgsql(cs))` reads `ConnectionStrings:Default` |
| Health checks | on: one per database, Redis and RabbitMQ in use | served by `app.UseFunctionalKit()` at `/health`, `/health/ready`, `/health/live` |
| OpenTelemetry traces, metrics, logs | collected | set `OTEL_EXPORTER_OTLP_ENDPOINT` → exported over OTLP |
| Configuration check | on | a typo or bad value stops startup with a fix-it message |

At startup FunctionalKit logs what it chose, for example
`FunctionalKit ready: cache=memory + redis, queue=rabbitmq, health checks=redis, rabbitmq, telemetry=otlp http://localhost:4317`.

### Mistakes fail fast, with the fix in the message

`AddFunctionalKit()` checks its configuration before the app starts. A typo in the `FunctionalKit` section
(which .NET would otherwise ignore silently), a value of the wrong type, a malformed Redis or RabbitMQ
connection string or an invalid OTLP endpoint all stop startup with one message that lists every problem:

```text
FunctionalKit found 2 configuration problems:

1. FunctionalKit:Behaviours is not a FunctionalKit setting, so it would be ignored.
   Did you mean FunctionalKit:Behaviors?

2. ConnectionStrings:RabbitMQ = "localhost:5672" is not a valid RabbitMQ connection string: it must be an amqp:// or amqps:// URI.
   Fix: set it in appsettings.json (or appsettings.Development.json):
     "ConnectionStrings": { "RabbitMQ": "amqp://guest:guest@localhost:5672" }
   or as an environment variable: ConnectionStrings__RabbitMQ=amqp://guest:guest@localhost:5672
   No server running locally? docker run -d -p 5672:5672 -p 15672:15672 rabbitmq:4-management-alpine
```

Passwords are masked in these messages. A missing database connection string is reported the same way by
`AddFunctionalKitDbContext`. Redis and RabbitMQ are optional, so a missing one falls back to memory; to make one
mandatory (in production, say) set `FunctionalKit:RequireRedis` or `FunctionalKit:RequireRabbitMq` to `true`.
In Production, an in-process queue also logs a warning at startup.

### Health checks

`AddFunctionalKit()` registers a check for Redis and RabbitMQ when it uses them, and `AddFunctionalKitDbContext`
one for the database. `app.UseFunctionalKit()` serves them as JSON:

| Endpoint | Runs | Use for |
|---|---|---|
| `/health/live` | no checks: the process is up | Kubernetes liveness probe |
| `/health/ready` | checks tagged `ready` (database, Redis, RabbitMQ) | readiness probe, load balancer |
| `/health` | every check, yours included | people |

Add your own with `builder.Services.AddHealthChecks().AddCheck(...)`. Change the base path with
`FunctionalKit:HealthChecks:Path`, turn everything off with `FunctionalKit:HealthChecks:Enabled=false`.

### OpenTelemetry

Traces, metrics and logs are collected for incoming requests (with `AddFunctionalKitAspNetCore()`), HttpClient,
the .NET runtime, EF Core and Npgsql metrics, RabbitMQ, and FunctionalKit itself: each query, command, notification
and consumed message gets a span (`query GetUser`, `consume OrderPlaced`). Health check requests are not traced.

Export starts as soon as an OTLP endpoint is set, which is what Aspire, Grafana, Jaeger, Honeycomb, Datadog
and most collectors accept:

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317
OTEL_SERVICE_NAME=orders-api   # optional, defaults to the application name
```

The standard `OTEL_*` variables all apply (`OTEL_EXPORTER_OTLP_PROTOCOL`, `OTEL_EXPORTER_OTLP_HEADERS`,
`OTEL_SDK_DISABLED`...). A local dashboard: `docker run -d -p 18888:18888 -p 4317:18889 mcr.microsoft.com/dotnet/aspire-dashboard:13`.
Turn it off with `FunctionalKit:OpenTelemetry:Enabled=false`. Add your own sources with
`builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddSource("MyApp"))`.
FunctionalKit already calls `UseOtlpExporter()` when an endpoint is set, so do not add `AddOtlpExporter()` on top.

### Turning on infrastructure is just connection strings

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Database=app;Username=app;Password=app",
    "Redis": "localhost:6379",
    "RabbitMQ": "amqp://guest:guest@localhost:5672",
    "MongoDB": "mongodb://localhost:27017/app",
    "Kafka": "localhost:9092"
  }
}
```

MongoDB and Kafka need their package installed (`dotnet add package FunctionalKit.MongoDB` /
`FunctionalKit.Queue.Kafka`); there is no extra call to make, `AddFunctionalKit()` finds installed packages
on its own. If a connection string is set but its package is missing, the startup log says which package to add.

Redis also accepts the URL form most hosting providers hand out: `redis://user:password@host:6379/0`
(`rediss://` for TLS).

Environment variables work the same way (`ConnectionStrings__Redis=...`), which suits Docker and Kubernetes. Remove a line and FunctionalKit falls back to the in-memory version.

### Optional overrides

Everything has a default, so this section is only for when you want something different:

```json
{
  "FunctionalKit": {
    "Behaviors": {
      "EnableRetry": true,
      "MaxRetries": 3,
      "EnableCircuitBreaker": true,
      "SlowQueryThresholdMs": 1000
    },
    "Queue": { "MaxRetries": 5, "MaxConcurrency": 4 },
    "EnableQueue": true,
    "UseRedisWhenConfigured": true,
    "UseRabbitMqWhenConfigured": true,
    "RequireRedis": false,
    "RequireRabbitMq": false,
    "HealthChecks": { "Enabled": true, "Path": "/health" },
    "OpenTelemetry": { "Enabled": true, "ServiceName": "orders-api", "OtlpEndpoint": "http://localhost:4317" }
  }
}
```

or in code: `builder.AddFunctionalKit(o => o.Behaviors.EnableRetry = true);`

### MongoDB, Kafka and JWT (optional packages)

Install the package and set the connection string or settings below; `AddFunctionalKit()` does the rest.

| Package | Detected from | You get | Health check |
|---|---|---|---|
| `FunctionalKit.MongoDB` | `ConnectionStrings:MongoDB` or `Mongo` (`mongodb://` or `mongodb+srv://`) | singleton `IMongoClient`, `IMongoDatabase` (database from the URL, else `FunctionalKit:MongoDB:DatabaseName`, else the app name), driver traces, Guids stored as standard UUIDs | `mongodb` |
| `FunctionalKit.Queue.Kafka` | `ConnectionStrings:Kafka`: `host:9092[,host2:9092][;client.setting=value...]` | `IMessageBus` over Kafka: one topic per message type, consumer group = app name, at-least-once, failed messages copied to `{topic}.dead-letter`, trace context in headers | `kafka` |
| `FunctionalKit.Authentication` | `FunctionalKit:Jwt` (or the common `Jwt:Key` / `Jwt:Issuer` / `Jwt:Audience`), or `Authentication:Schemes:Bearer` from `dotnet user-jwts` | JWT bearer authentication + authorization; `JwtTokenIssuer` to sign tokens when a signing key is set | - |

```json
{
  "FunctionalKit": {
    "MongoDB": { "DatabaseName": "shop", "Required": false },
    "Kafka": { "GroupId": "orders-api", "CreateTopics": true, "DeadLetterTopics": true, "Required": false },
    "Jwt": {
      "Authority": "https://login.example.com/realms/shop",   // tokens from Keycloak, Auth0, Entra ID...
      "Audience": "shop-api",
      "RequireAuthenticatedUser": false                        // true: every endpoint needs a user
    }
  }
}
```

For tokens the app signs itself, set `FunctionalKit:Jwt:SigningKey` (32+ characters, from user-secrets or an
environment variable), `Issuer` and `Audience`, then inject `JwtTokenIssuer` in a login endpoint:
`tokens.CreateToken(userId, roles: ["admin"])`. Protect endpoints with `.RequireAuthorization()`.
Kafka connection strings can carry client settings after semicolons, for example Confluent Cloud:
`broker:9092;security.protocol=SASL_SSL;sasl.mechanism=PLAIN;sasl.username=KEY;sasl.password=SECRET`.
Set both Kafka and RabbitMQ and startup asks you to pick one.

### Third-party integrations (FunctionalKit.Integrations)

One standard for every adapter to an outside service: `IIntegration<TRequest, TResponse>.CallAsync` returns
`Result<TResponse, IntegrationError>` and never throws for a failed call (cancelling still throws).
`IntegrationError.Kind` is one of `Validation`, `Unauthorized`, `NotFound`, `Conflict`, `RateLimited`, `Timeout`,
`Unavailable`, `Rejected` or `Unexpected`, with `StatusCode`, the provider's `Code`, `RetryAfter` and `IsTransient`.
Install the package and `AddFunctionalKit()` registers every integration class in the app and every entry of
`FunctionalKit:Integrations`. There are two ways to use it.

**1. Inherit and override.** The class name (without `Integration`, `Adapter` or `Client`) or `[Integration("Name")]`
picks its settings in `FunctionalKit:Integrations:{Name}`:

```csharp
[Integration("Momo", BaseUrl = "https://payment.momo.vn")]   // BaseUrl here is a default; config wins
public sealed class MomoPayment : HttpIntegration<CreatePayment, PaymentResult>
{
    protected override HttpRequestMessage BuildRequest(CreatePayment r)
    {
        var request = Post("v2/gateway/api/create", r);            // JSON body, path relative to BaseUrl
        request.Headers.Add("Idempotency-Key", r.OrderId);         // makes the POST safe to retry
        return request;
    }

    // Optional hooks to override:
    //   PrepareRequestAsync(message, request, ct)  sign the request (runs before the configured auth)
    //   ReadResponseAsync(response, request, ct)   providers that answer 200 with an error code in the body
    //   MapErrorAsync(response, ct)                read the provider's error format into IntegrationError
    //   CanRetry(request), OperationName(request), JsonOptions
}

// Inject the class itself or the contract:
public class Checkout(IIntegration<CreatePayment, PaymentResult> payments) { ... }
```

For a provider you call through its SDK, inherit `IntegrationBase<TRequest, TResponse>`, override `ExecuteAsync`
and, if needed, `MapException` to turn the SDK's exceptions into errors. Retries, timeout, circuit breaker,
logs and telemetry are the same.

**2. Use the ready-made HTTP integration.** Settings only, no class:

```json
"FunctionalKit": {
  "Integrations": {
    "Weather": {
      "BaseUrl": "https://api.weather.example/v1",
      "Timeout": "00:00:10",
      "Retry": { "MaxRetries": 2, "Delay": "00:00:00.200" },
      "Auth": { "Type": "ApiKey", "Name": "X-Api-Key", "Value": "from user-secrets" },
      "Headers": { "X-Partner": "shop" }
    }
  }
}
```

```csharp
public class Forecasts([FromKeyedServices("Weather")] IHttpIntegration weather)
{
    public Task<Result<Forecast, IntegrationError>> Today(string city) => weather.GetAsync<Forecast>($"forecast?city={city}");
}
```

Every integration, either way:

- **Auth** (`Auth:Type`): `ApiKey` (header, or `"In": "Query"`), `Bearer`, `Basic`, `OAuth2` client credentials
  (`TokenUrl`, `ClientId`, `ClientSecret`, `Scope`; the token is cached until it expires).
- **Retries** of transient failures (timeouts, 429 with `Retry-After`, 5xx, connection errors) with exponential
  backoff. POST and PATCH are only retried with an `Idempotency-Key` header or `Retry:RetryUnsafeMethods = true`,
  so a payment is never sent twice by accident. Non-HTTP integrations can override `CanRetry`.
- **Timeout** per attempt (default 30 s) and a **circuit breaker** (`CircuitBreaker:*`, on by default).
- **Logs** under `FunctionalKit.Integrations.{Name}`, a trace span per call and metrics
  `functionalkit.integration.calls` / `functionalkit.integration.duration` (source and meter
  `FunctionalKit.Integrations`, collected by `AddFunctionalKit()`'s OpenTelemetry).
- **Startup errors with fixes**: a missing `BaseUrl`, missing credentials, typos in the section or an entry that
  matches no class all stop the app with the setting to add.

Without `AddFunctionalKit()`: `services.AddIntegration<MomoPayment>()`, `services.AddHttpIntegration("Weather")` or
`services.AddFunctionalKitIntegrations(configuration)`. To change an integration's `HttpClient` (for example a
test handler), use `services.AddHttpClient(IntegrationNames.HttpClientFor("Momo"))`.

### Using only some packages

Each package also works alone. For example, just the functional types:

```bash
dotnet add package FunctionalKit
```

Or messaging without the hosting conventions:

```csharp
builder.Services.AddFunctionalKit(options =>
{
    options.EnableLogging = true;
    options.EnableValidation = true;
    options.EnableCaching = true;
    options.EnableRetry = true;
}, typeof(Program).Assembly);
```

### Queue in two classes

```csharp
public record OrderPlaced(int OrderId);

public class SendReceipt(IEmailSender email) : IMessageConsumer<OrderPlaced>
{
    public Task ConsumeAsync(OrderPlaced message, CancellationToken ct) => email.SendReceiptAsync(message.OrderId, ct);
}

// anywhere:
await bus.PublishAsync(new OrderPlaced(42));
```

Failed consumers are retried (`FunctionalKit:Queue:MaxRetries`). With RabbitMQ, each message type gets a durable queue named after the type, or `[QueueName("orders")]`.

## 🎯 Core Patterns

### 🔹 Optional Pattern - Say Goodbye to Null Reference Exceptions

```csharp
// ❌ Old way - Prone to NullReferenceException
public string GetUserEmail(int userId)
{
    var user = _userRepository.FindById(userId);
    if (user?.Profile?.Email != null)
        return user.Profile.Email;
    return "unknown@example.com";
}

// ✅ New way - Type-safe and explicit
public string GetUserEmail(int userId)
{
    return _userRepository.FindByIdAsync(userId)
        .FlatMap(user => user.Profile.ToOptional())
        .FlatMap(profile => profile.Email.ToOptional())
        .Filter(email => !string.IsNullOrWhiteSpace(email))
        .OrElse("unknown@example.com");
}

// 🚀 Advanced Optional operations
public async Task<Optional<UserProfile>> GetCompleteUserProfileAsync(int userId)
{
    return await _userRepository.FindByIdAsync(userId)
        .Filter(user => user.IsActive)                    // Only active users
        .FlatMapAsync(user => GetProfileAsync(user.Id))   // Async chaining
        .Filter(profile => profile.IsComplete);           // Only complete profiles
}
```

### ⚡ Result Pattern - Error Handling Without Exceptions

```csharp
// ❌ Old way - Exception-based error handling
public async Task<User> CreateUserAsync(CreateUserRequest request)
{
    if (string.IsNullOrEmpty(request.Email))
        throw new ValidationException("Email is required");
    
    var existingUser = await _userRepository.FindByEmailAsync(request.Email);
    if (existingUser != null)
        throw new ConflictException("Email already exists");
    
    // More code that can throw exceptions...
}

// ✅ New way - Explicit error handling
public async Task<Result<User>> CreateUserAsync(CreateUserRequest request)
{
    return await Railway.StartWith(request)
        .Then(ValidateRequest)                           // Returns Result<CreateUserRequest>
        .Then(async req => await CheckEmailUniqueness(req))  // Returns Result<CreateUserRequest>
        .Then(CreateUserEntity)                         // Returns Result<User>
        .Then(async user => await SaveUserAsync(user))  // Returns Result<User>
        .TapError(error => _logger.LogWarning("User creation failed: {Error}", error));
}

// 🔗 Railway Programming - Chain operations seamlessly
public async Task<Result<OrderResult>> ProcessOrderAsync(CreateOrderRequest request)
{
    return await Railway.StartWith(request)
        .Then(ValidateOrder)                    // Validation
        .Then(async req => await ReserveInventory(req))  // Inventory check
        .Then(async req => await ProcessPayment(req))    // Payment processing
        .Then(async order => await CreateOrder(order))   // Order creation
        .ThenDo(async order => await PublishEvents(order)) // Side effects
        .Recover(async error => await HandleFailure(error)); // Error recovery
}
```

### 📨 Messaging System - Clean CQRS Implementation

```csharp
// 🔍 Query (Read Operation)
public record GetUserQuery(int UserId) : IQuery<Result<UserDto>>;

public class GetUserHandler : IQueryHandler<GetUserQuery, Result<UserDto>>
{
    private readonly IUserRepository _repository;

    public async Task<Result<UserDto>> HandleAsync(GetUserQuery query, CancellationToken ct = default)
    {
        return await _repository.FindByIdAsync(query.UserId)
            .ToResult($"User {query.UserId} not found")
            .MapAsync(user => new UserDto
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email,
                IsActive = user.IsActive
            });
    }
}

// ✏️ Command (Write Operation) with Validation
public record CreateUserCommand(string Name, string Email, string Password) : ICommand<Result<int>>, IValidatable
{
    public Validation<Unit> Validate()
    {
        return ValidateName(Name)
            .Combine(ValidateEmail(Email), (name, email) => name)
            .Combine(ValidatePassword(Password), (nameEmail, password) => Unit.Value);
    }

    private Validation<string> ValidateName(string name) =>
        string.IsNullOrWhiteSpace(name) 
            ? Validation<string>.Failure("Name is required")
            : name.Length < 2
                ? Validation<string>.Failure("Name must be at least 2 characters")
                : Validation<string>.Success(name);
}

// 🎮 Usage in Controller - Clean and Simple
[ApiController]
[Route("api/[controller]")]
public class UsersController : ControllerBase
{
    private readonly IMessenger _messenger;

    public UsersController(IMessenger messenger) => _messenger = messenger;

    [HttpGet("{id}")]
    public async Task<ActionResult<UserDto>> GetUser(int id)
    {
        var result = await _messenger.QueryAsync(new GetUserQuery(id));
        return result.Match(
            onSuccess: user => Ok(user),
            onFailure: error => NotFound(new { Error = error })
        );
    }

    [HttpPost]
    public async Task<ActionResult<int>> CreateUser(CreateUserCommand command)
    {
        var result = await _messenger.SendAsync(command);
        return result.Match(
            onSuccess: userId => CreatedAtAction(nameof(GetUser), new { id = userId }, userId),
            onFailure: error => BadRequest(new { Error = error })
        );
    }
}
```

### ✅ Validation Pattern - Collect All Errors at Once

```csharp
// ❌ Old way - Stops at first error
public async Task<IActionResult> CreateUser(CreateUserRequest request)
{
    if (string.IsNullOrEmpty(request.Name))
        return BadRequest("Name is required");  // Stops here!
    
    if (string.IsNullOrEmpty(request.Email))
        return BadRequest("Email is required");  // User never sees this
    
    // More validations...
}

// ✅ New way - Shows ALL errors at once
public record CreateUserRequest(string Name, string Email, int Age, string Password);

public Validation<CreateUserRequest> ValidateCreateUser(CreateUserRequest request)
{
    return ValidateName(request.Name)
        .Combine(ValidateEmail(request.Email), (name, email) => name)
        .Combine(ValidateAge(request.Age), (nameEmail, age) => nameEmail)
        .Combine(ValidatePassword(request.Password), (all, password) => request);
}

// Result: Returns ALL validation errors at once
// ✨ User gets: ["Name is required", "Email format invalid", "Password too weak"]
// Instead of just: ["Name is required"]
```

## 🏆 Key Advantages

### 🛡️ **Bulletproof Type Safety**
```csharp
// Compile-time safety - No more runtime surprises!
Optional<User> user = await _userRepository.FindByIdAsync(userId);
// ✅ Compiler forces you to handle the "not found" case
string email = user.Map(u => u.Email).OrElse("No email");

Result<Order> orderResult = await _orderService.CreateOrderAsync(request);
// ✅ Compiler forces you to handle both success and failure cases
return orderResult.Match(
    onSuccess: order => Ok(order),
    onFailure: error => BadRequest(error)
);
```

### ⚡ **Performance Optimized**
```csharp
// Zero-allocation operations with readonly structs
Optional<string> result = Some("Hello World")
    .Map(s => s.ToUpper())          // No heap allocations
    .Filter(s => s.Length > 5)      // No boxing
    .Map(s => s + "!");             // Optimized transformations

// Reflection caching reduces overhead by 90%
var result = await _messenger.QueryAsync(new GetUserQuery(123)); // Cached handler lookup
```

### 👨‍💻 **Superior Developer Experience**
```csharp
// IntelliSense guides you through the happy path
return await _userRepository.FindByIdAsync(userId)
    .ToResult("User not found")
    .Then(user => ValidateUser(user))       // ✅ Automatic error propagation
    .Then(user => EnrichUserData(user))     // ✅ Chain operations safely
    .Then(user => FormatResponse(user))     // ✅ Transform without null checks
    .TapError(error => _logger.LogError(error)); // ✅ Side effects made explicit
```

### 🏢 **Enterprise Ready**
```csharp
// Built-in patterns for production applications
public record GetProductQuery(int ProductId) : IQuery<ProductDto>, ICacheable, IRequireAuthorization
{
    public string CacheKey => $"product:{ProductId}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(15);
    public string[] RequiredRoles => new[] { "User", "Admin" };
}

// Automatic: Caching + Authorization + Logging + Performance Monitoring + Retry Logic
// All through pipeline behaviors - no boilerplate code!
```

## 🎛️ Configuration & Behaviors

### Individual Behavior Registration
```csharp
// Pick and choose what you need
services.AddFunctionalKitLogging();              // 📝 Request/response logging
services.AddFunctionalKitValidation();           // ✅ Automatic validation
services.AddFunctionalKitCaching();              // ⚡ Result caching
services.AddFunctionalKitPerformanceMonitoring(500); // 📊 Performance tracking
services.AddFunctionalKitRetry(maxRetries: 3);   // 🔄 Automatic retry
services.AddFunctionalKitCircuitBreaker(failureThreshold: 5); // 🔌 Fault tolerance
```

### Environment-Specific Configuration
```csharp
// Different setups for different environments
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddFunctionalKit(options =>
    {
        options.EnableLogging = true;
        options.EnableValidation = true;
        options.SlowQueryThresholdMs = 100; // Strict performance monitoring
    });
}
else if (builder.Environment.IsProduction())
{
    builder.Services.AddFunctionalKit(options =>
    {
        options.EnableLogging = true;
        options.EnableValidation = true;
        options.EnableCaching = true;
        options.EnablePerformanceMonitoring = true;
        options.EnableRetry = true;
        options.SlowQueryThresholdMs = 1000;
        options.MaxRetries = 3;
    });
}
```

## 🎯 Real-World Examples

### **E-commerce Order Processing**
```csharp
public class OrderProcessor
{
    public async Task<Result<OrderResult>> ProcessOrderAsync(CreateOrderRequest request)
    {
        return await Railway.StartWith(request)
            .Then(ValidateCustomer)                    // Customer validation
            .Then(async req => await ValidateInventory(req))    // Stock checking
            .Then(async req => await CalculatePricing(req))     // Price calculation
            .Then(async req => await ProcessPayment(req))       // Payment processing
            .Then(async order => await CreateOrder(order))      // Order creation
            .ThenDo(async order => await SendConfirmationEmail(order)) // Notifications
            .ThenDo(async order => await UpdateInventory(order))       // Inventory update
            .Recover(async error => await HandleOrderFailure(error));  // Error recovery
    }
}
```

### **File Processing Pipeline**
```csharp
public async Task<Result<ProcessedDocument>> ProcessDocumentAsync(UploadedFile file)
{
    return await Railway.StartWith(file)
        .ThenIf(f => f.Size < 10_000_000, "File too large")
        .ThenIf(f => SupportedFormats.Contains(f.Extension), "Unsupported format")
        .Then(async f => await ScanForViruses(f))
        .Then(async f => await ExtractText(f))
        .Then(async doc => await ProcessContent(doc))
        .Then(async doc => await SaveToDatabase(doc))
        .TapError(async error => await LogProcessingFailure(file, error));
}
```

### **External API Integration**
```csharp
public async Task<Optional<WeatherData>> GetWeatherAsync(string city)
{
    return await _httpClient.GetStringAsync($"/weather/{city}")
        .ToResult()                                    // Catch HTTP exceptions
        .Then(json => ParseWeatherData(json))          // Parse JSON safely
        .Filter(data => data.IsValid)                  // Validate data
        .ToOptional();                                 // Convert to Optional
}

// Usage with fallback
var weather = await GetWeatherAsync("New York")
    .Or(() => GetWeatherAsync("NYC"))                 // Try alternative
    .OrElseGet(() => GetDefaultWeather());             // Fallback data
```

## 🗃️ Repository & Data Access Patterns

FunctionalKit includes powerful repository patterns and Entity Framework Core integration:

### **🔧 Simple Repository Setup**
```bash
dotnet add package FunctionalKit.EntityFrameworkCore
dotnet add package Microsoft.EntityFrameworkCore.SqlServer   # or Npgsql, Sqlite, ...
```

```csharp
// Program.cs - one line: DbContext + unit of work + repository factory.
// The connection string is found by convention: ConnectionStrings:AppDb, :App, :Default or :DefaultConnection.
builder.AddFunctionalKitDbContext<AppDbContext>((options, cs) => options.UseSqlServer(cs));
```

The manual way still works:

```csharp
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddFunctionalKitRepositories();
builder.Services.AddUnitOfWork<AppDbContext>();
```

### **📂 Generic Repository Pattern**
```csharp
// Built-in generic repository with Optional returns
public class UserService
{
    private readonly IRepository<User, int> _userRepository;

    public async Task<Optional<UserDto>> GetUserAsync(int id)
    {
        return await _userRepository.GetByIdAsync(id)
            .MapAsync(user => new UserDto
            {
                Id = user.Id,
                Name = user.Name,
                Email = user.Email
            });
    }

    public async Task<IEnumerable<UserDto>> GetActiveUsersAsync()
    {
        return await _userRepository
            .Query(user => user.IsActive)
            .Include(u => u.Profile)
            .Select(user => new UserDto { /* mapping */ })
            .ToListAsync();
    }
}
```

### **🏗️ Custom Repository Implementation**
```csharp
// Create specific repositories when needed
public class UserRepository : RepositoryBase<User, int, AppDbContext>
{
    public UserRepository(AppDbContext context) : base(context) { }

    // Custom business-specific methods
    public async Task<Optional<User>> FindByEmailAsync(string email)
    {
        return await GetFirstAsync(u => u.Email == email);
    }

    public async Task<IEnumerable<User>> GetActiveUsersWithProfileAsync()
    {
        return await GetAllAsync(
            predicate: u => u.IsActive,
            includes: u => u.Profile, u => u.Roles
        );
    }

    // Override ID handling if needed
    protected override int GetEntityId(User entity) => entity.Id;
    protected override Expression<Func<User, bool>> GetByIdExpression(int id) => 
        user => user.Id == id;
}
```

### **🎯 Unit of Work Pattern**
```csharp
public class OrderService
{
    private readonly IUnitOfWork<AppDbContext> _unitOfWork;

    public async Task<Result<OrderDto>> CreateOrderAsync(CreateOrderRequest request)
    {
        var userRepo = _unitOfWork.Repository<User, int>();
        var orderRepo = _unitOfWork.Repository<Order, int>();

        return await Railway.StartWith(request)
            .Then(async req => await ValidateCustomer(userRepo, req.CustomerId))
            .Then(req => CreateOrderEntity(req))
            .Then(async order => 
            {
                orderRepo.Add(order);
                await _unitOfWork.SaveChangesAsync();
                return Result<Order>.Success(order);
            })
            .MapAsync(order => MapToDto(order));
    }
}
```

### **📊 Advanced Querying with Extensions**
```csharp
public class ProductService
{
    public async Task<(IEnumerable<ProductDto> products, int totalCount)> GetProductsAsync(
        ProductSearchRequest request)
    {
        var query = _productRepository.Query()
            .Where(p => p.IsActive)
            .IncludeMultiple("Category", "Reviews")
            .OrderByExt(p => p.Name, request.SortDescending);

        if (!string.IsNullOrEmpty(request.SearchTerm))
        {
            query = query.Where(p => p.Name.Contains(request.SearchTerm) || 
                                   p.Description.Contains(request.SearchTerm));
        }

        if (request.CategoryId.HasValue)
        {
            query = query.Where(p => p.CategoryId == request.CategoryId.Value);
        }

        var (products, totalCount) = await query.GetPagedAsync(
            request.PageNumber, 
            request.PageSize);

        var productDtos = products.Select(MapToDto);
        return (productDtos, totalCount);
    }
}
```

### **🏭 Repository Factory Pattern**
```csharp
public class MultiContextService
{
    private readonly IRepositoryFactory _repositoryFactory;

    public async Task<Result<SyncResult>> SyncDataBetweenContextsAsync()
    {
        // Work with multiple database contexts
        using var userContext = _repositoryFactory.CreateUnitOfWork<UserDbContext>();
        using var analyticsContext = _repositoryFactory.CreateUnitOfWork<AnalyticsDbContext>();

        var userRepo = userContext.Repository<User, int>();
        var analyticsRepo = analyticsContext.Repository<UserActivity, int>();

        // Sync logic here...
        return Result<SyncResult>.Success(new SyncResult());
    }
}
```

### **🔍 Repository Features**

#### **Safe Operations with Optional Returns**
```csharp
// All find operations return Optional<T> - no null reference exceptions!
Optional<User> user = await _repository.GetByIdAsync(123);
Optional<User> firstAdmin = await _repository.GetFirstAsync(u => u.IsAdmin);

// Safe existence checks
bool userExists = await _repository.ExistsAsync(123);
bool hasAdmins = await _repository.ExistsAsync(u => u.IsAdmin);
```

#### **Flexible Include Patterns**
```csharp
// String-based includes
var user = await _repository.GetByIdAsync(123, "Profile", "Profile.Address");

// Expression-based includes (strongly typed)
var user = await _repository.GetByIdAsync(123, 
    u => u.Profile, 
    u => u.Profile.Address,
    u => u.Orders);

// Query builder pattern
var users = await _repository
    .Query(u => u.IsActive)
    .IncludeMultiple(u => u.Profile, u => u.Roles)
    .ToListAsync();
```

#### **Batch Operations**
```csharp
// Efficient batch operations
var users = GetUsersToUpdate();
_repository.UpdateRange(users);
await _unitOfWork.SaveChangesAsync();

// Or individual operations
_repository.Add(newUser);
_repository.Update(existingUser);
_repository.Delete(userToDelete);
await _unitOfWork.SaveChangesAsync();
```

### **🎨 Repository Configuration**
```csharp
// Register repositories with dependency injection
public static class ServiceRegistration
{
    public static IServiceCollection AddRepositories(this IServiceCollection services)
    {
        // Generic repositories (automatic)
        services.AddFunctionalKitRepositories();

        // Custom repositories
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IOrderRepository, OrderRepository>();

        // Unit of Work for each context
        services.AddUnitOfWork<AppDbContext>();
        services.AddUnitOfWork<AnalyticsDbContext>();

        return services;
    }
}
```

### **🚀 Why Use FunctionalKit Repositories?**

✅ **Type Safety** - Optional<T> returns eliminate null reference exceptions  
✅ **Consistent API** - Same patterns across all repositories  
✅ **Flexible Querying** - Both simple and complex query support  
✅ **Performance Optimized** - Efficient include patterns and batch operations  
✅ **Unit of Work** - Proper transaction handling  
✅ **Multi-Context Support** - Work with multiple databases easily  
✅ **EF Core Integration** - Seamless Entity Framework Core integration

## 🛠️ Building and releasing

```bash
dotnet test tests/FunctionalKit.Tests              # unit tests
dotnet test tests/FunctionalKit.IntegrationTests   # real Redis + RabbitMQ via Testcontainers (needs Docker)
```

Integration tests pull `redis:7-alpine` and `rabbitmq:4-alpine`; set `FK_TEST_REDIS_IMAGE` /
`FK_TEST_RABBITMQ_IMAGE` to use other images or a registry mirror.

The `CI/CD` workflow runs **only when a pull request is merged into `main`** (no runs on pull requests or other branches).
It builds, runs both test suites, packs every package, builds a project from the template, then publishes to nuget.org.
To release, bump `<Version>` in `Directory.Build.props` and the template's `FunctionalKitVersion` default
(the build fails if they differ). A merge without a version bump publishes nothing. Publishing uses NuGet Trusted Publishing
(no stored API key): it needs a Trusted Publishing policy on nuget.org for this repository and workflow `ci-cd.yml`,
and the repository variable `NUGET_USER` set to the nuget.org user name.

## 📚 Documentation & Resources

- **[🚀 Getting Started Guide](doc/GETTINGS_STARTED.md)** - Quick setup and first examples
- **[🎯 Core Patterns Deep Dive](doc/CORE_PATTERNS.md)** - Optional, Result, Either, Validation
- **[📨 CQRS & Messaging Guide](doc/CQRS_GUIDE.md)** - Complete messaging system usage
- **[⚙️ Pipeline Behaviors](doc/PIPELINE_BEHAVIORS.md)** - Cross-cutting concerns and behaviors
- **[📖 Complete API Reference](doc/API_REFERENCE.md)** - Every method and extension documented

## 🔄 Migration Guide

### **From FunctionalKit 8.x to 10.0**

10.0 targets .NET 10 and splits the single package into several. Namespaces did not change, so in most projects you only add package references:

| You used | Add package |
|---|---|
| `Optional`, `Result`, `Either`, `Validation`, extensions | `FunctionalKit` (as before) |
| `IMessenger`, handlers, behaviors, `AddFunctionalKit(...)` | `FunctionalKit.Messaging` |
| `IRepository`, `IUnitOfWork`, `AddUnitOfWork`, `GetPagedAsync` | `FunctionalKit.EntityFrameworkCore` |

Behavior changes worth knowing:

- Pipeline behaviors now run for the request's real type. Before, behaviors with extra constraints (validation, caching, circuit breaker) were silently skipped; now they run as documented.
- Handler exceptions reach the caller unwrapped (no more `PipelineBehaviorException` around them). Notification handler failures are still wrapped.
- `Messenger` runs behaviors itself; `PipelineMessenger` is kept but marked obsolete.
- Query caching uses `HybridCache` instead of `IMemoryCache`, so Redis can be added without code changes. `Result` and `Optional` now serialize to JSON.
- `IUnitOfWork.Dispose()` no longer disposes the `DbContext`, which belongs to the DI scope. `SaveChangesAsync` and `GetPagedAsync` take a `CancellationToken`.
- `QueryPerformanceBehavior`, `QueryRetryBehavior` and `QueryCircuitBreakerBehavior` read their settings from `BehaviorOptions`; enabling performance monitoring or retry no longer fails at startup.
- `ValidationException.Errors` lists each error separately.

### **From Traditional Null Handling**
```csharp
// Before: Unsafe and verbose
User user = _userRepository.FindById(id);
if (user?.Profile?.Settings?.Theme != null)
{
    return user.Profile.Settings.Theme;
}
return "default";

// After: Safe and concise
return _userRepository.FindByIdAsync(id)
    .FlatMap(u => u.Profile.ToOptional())
    .FlatMap(p => p.Settings.ToOptional())
    .FlatMap(s => s.Theme.ToOptional())
    .OrElse("default");
```

### **From MediatR**
```csharp
// MediatR syntax
public class Handler : IRequestHandler<Query, Response> { }
services.AddMediatR(typeof(Handler));
await _mediator.Send(new Query());

// FunctionalKit syntax (almost identical!)
public class Handler : IQueryHandler<Query, Response> { }
services.AddFunctionalKit(Assembly.GetExecutingAssembly());
await _messenger.QueryAsync(new Query());
```

### **From Exception-Based Error Handling**
```csharp
// Before: Exceptions for control flow
try
{
    var result = await SomeOperation();
    return Ok(result);
}
catch (ValidationException ex)
{
    return BadRequest(ex.Message);
}
catch (NotFoundException ex)
{
    return NotFound(ex.Message);
}

// After: Explicit error handling
var result = await SomeOperationResult();
return result.Match(
    onSuccess: value => Ok(value),
    onFailure: error => error.Contains("not found") 
        ? NotFound(error) 
        : BadRequest(error)
);
```

## ⚡ Performance Characteristics

- **🚀 Zero allocation** for most operations using readonly structs
- **📈 90% reduction** in reflection overhead through caching
- **🎯 Memory efficient** lazy evaluation and optimized collections
- **⚡ Async optimized** patterns with proper ConfigureAwait usage
- **📦 Minimal dependencies** - only essential Microsoft.Extensions packages

## 🛡️ Production Battle-Tested

```csharp
// Real-world production patterns included
public class ProductionOrderService
{
    public async Task<Result<Order>> ProcessOrderAsync(OrderRequest request)
    {
        return await Railway.StartWith(request)
            .Then(ValidateRequest)                     // ✅ Input validation
            .Then(async req => await CheckInventory(req))   // 📦 Inventory check
            .Then(async req => await ProcessPayment(req))   // 💳 Payment processing
            .Then(async order => await SaveOrder(order))    // 💾 Database operation
            .ThenDo(async order => await PublishOrderCreatedEvent(order)) // 📤 Event publishing
            .TapError(async error => await LogOrderFailure(error))       // 📝 Error logging
            .Recover(async error => await CreatePendingOrder(error));    // 🔄 Graceful degradation
    }
}

// Automatic behaviors applied:
// 🔍 Logging: Request/response automatically logged
// ⚡ Performance: Slow operations detected and logged  
// 🔄 Retry: Transient failures automatically retried
// 🛡️ Circuit Breaker: Protection against cascading failures
// ✅ Validation: Automatic validation for IValidatable commands
// ⚡ Caching: Results cached for ICacheable queries
```

## 🤝 Contributing

We welcome contributions! Whether it's bug fixes, new features, or documentation improvements.

### Development Setup
Requires the .NET 10 SDK.

```bash
git clone https://github.com/lqviet45/FunctionalKit.git
cd FunctionalKit
dotnet build
dotnet test
dotnet run --project samples/FunctionalKit.Sample.Api
```

Layout: `src/` has one folder per NuGet package, `tests/` the test suite, `samples/` a zero-config web API. Package versions live in `Directory.Packages.props`, the shared version and metadata in `Directory.Build.props`.

### Ways to Contribute
- 🐛 **Bug Reports** - Found an issue? Let us know!
- 💡 **Feature Requests** - Have an idea? We'd love to hear it!
- 📝 **Documentation** - Help improve our guides and examples
- 🧪 **Testing** - Help us achieve better test coverage
- 💻 **Code** - Submit pull requests for bug fixes or features

## 📄 License

Licensed under the **Apache License 2.0** - see the [LICENSE](LICENSE) file for details.

## 🙏 Acknowledgments

- **Functional Programming Languages** - Inspired by F#, Haskell, Scala, and Rust
- **Railway-Oriented Programming** - Concept by Scott Wlaschin
- **Java Optional Pattern** - For nullable reference safety
- **Community Feedback** - Shaped by real-world usage and feedback

## 📞 Support & Community

- **🐛 Issues**: [GitHub Issues](https://github.com/lqviet45/FunctionalKit/issues)
- **💬 Discussions**: [GitHub Discussions](https://github.com/lqviet45/FunctionalKit/discussions)
- **📦 NuGet**: [FunctionalKit Package](https://www.nuget.org/packages/FunctionalKit/)
- **📖 Documentation**: [Complete Guides](https://github.com/lqviet45/FunctionalKit/tree/main/doc)

---

<div align="center">

**Built with ❤️ for the .NET community**

*Transform your C# code with functional programming patterns*

*Write safer, more maintainable applications today!*

[**⭐ Star us on GitHub**](https://github.com/lqviet45/FunctionalKit) | [**📦 Get on NuGet**](https://www.nuget.org/packages/FunctionalKit/) | [**📖 Read the Docs**](https://github.com/lqviet45/FunctionalKit/tree/main/doc)

</div>