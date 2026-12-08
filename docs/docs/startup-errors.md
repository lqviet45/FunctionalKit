# Startup errors

`AddFunctionalKit()` checks its configuration before registering anything. Every problem it finds is collected into a single `FunctionalKitConfigurationException`, so one run shows them all. Each entry says which setting is wrong, why, and what to write instead.

## Example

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

## What is checked

| Problem | Example | Why it matters |
|---|---|---|
| Unknown key in `FunctionalKit` | `FunctionalKit:EnableQeue` | .NET ignores unknown keys silently, so the setting would never apply. The closest valid name is suggested. |
| Value of the wrong type | `MaxRetries = "three"` | Would throw later, during binding, with a less useful message |
| Section set to a single value | `FunctionalKit:Queue = "on"` | The section has its own settings; they are listed |
| Value out of range | `Queue:MaxConcurrency = 0` | Would hang or misbehave at runtime |
| Malformed Redis connection string | `redis://host/abc` | Would fail on the first cached query |
| Malformed RabbitMQ connection string | `localhost:5672` | Would fail on the first published message |
| Invalid OTLP endpoint | `localhost:4317` | Telemetry would silently go nowhere |
| Required service missing | `RequireRedis = true`, no `ConnectionStrings:Redis` | Production would quietly run on the in-memory fallback |
| Contradictory settings | `RequireRedis = true` with `EnableCaching = false` | Redis would never be used |
| Missing database connection string | `AddFunctionalKitDbContext<AppDb>` with no match | Reported by `AddFunctionalKitDbContext`, listing every name tried |

Passwords in connection strings are masked in these messages, so they are safe to paste into an issue or a chat.

## In tests

The exception type is public, so a test can assert that a configuration is rejected:

```csharp
var builder = Host.CreateApplicationBuilder();
builder.Configuration["FunctionalKit:Behaviours:EnableRetry"] = "true";

var ex = Assert.Throws<FunctionalKitConfigurationException>(() => builder.AddFunctionalKit());
Assert.Contains("Did you mean FunctionalKit:Behaviors?", ex.Message);
```

`ex.Problems` holds the individual messages.
