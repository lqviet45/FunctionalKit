# Connection strings

FunctionalKit finds infrastructure by connection string name. For each service, the names below are tried in order and the first one with a value is used. Set them in the standard `ConnectionStrings` section or as environment variables (`ConnectionStrings__Redis=...`).

## Detected names

| Service | Names tried, in order | Package | Without it |
|---|---|---|---|
| **Redis** (shared cache) | `Redis`, `Cache` | `FunctionalKit.Redis` (included in Hosting) | in-memory cache only (`FunctionalKit:Cache:Memory:Enabled=false` turns memory off when Redis is set) |
| **RabbitMQ** (queue) | `RabbitMQ`, `Queue`, `MessageBroker` | `FunctionalKit.Queue.RabbitMQ` (included in Hosting) | in-process queue |
| **Database** (EF Core) | the name you pass, `{ContextName}`, `{ContextName}` without `DbContext`/`Context`, `Default`, `DefaultConnection`, `Database` | `FunctionalKit.EntityFrameworkCore` | startup error listing the names tried |
| **MongoDB** | `MongoDB`, `Mongo` | `FunctionalKit.MongoDB` (install it; no code needed) | not registered |
| **Kafka** (queue) | `Kafka` | `FunctionalKit.Queue.Kafka` (install it; no code needed) | in-process or RabbitMQ queue |

MongoDB and Kafka are found once their package is installed: `AddFunctionalKit()` discovers installed FunctionalKit packages on its own. If a connection string is set but its package is missing, the startup log names the package to add.

For a context called `OrdersDbContext`, the database names tried are `OrdersDbContext`, `Orders`, `Default`, `DefaultConnection`, `Database`. So several contexts can each have their own connection string, and a single-database app can just use `Default`.

> [!NOTE]
> More providers are being added to zero-config. Each one follows the same pattern: a list of conventional names, a fallback when none is set, a health check, and a startup error that shows the expected format.

## Accepted formats

### Redis

| Form | Example |
|---|---|
| StackExchange.Redis | `localhost:6379` |
| with options | `redis.example.com:6380,password=secret,ssl=true` |
| URL | `redis://:secret@redis.example.com:6379/0` |
| URL with user (Redis 6+ ACL) | `redis://app:secret@redis.example.com:6379` |
| URL with TLS | `rediss://:secret@redis.example.com:6380` |

URLs, the form most hosting providers hand out, are converted to the StackExchange.Redis form. The path is the database number.

### RabbitMQ

An AMQP URI: `amqp://user:password@host:5672/vhost`, or `amqps://` for TLS. For example `amqp://guest:guest@localhost:5672`. A bare `host:port` is rejected at startup with the corrected form.

### MongoDB

A MongoDB URI: `mongodb://host:27017/database` or `mongodb+srv://user:password@cluster.example.net/database`. The database is taken from the URL, else from `FunctionalKit:MongoDB:DatabaseName`, else the application name. Settings: `FunctionalKit:MongoDB:{Enabled, DatabaseName, Required}`. Health check: `mongodb` (tagged `ready`).

### Kafka

A broker list: `host:9092` or `host1:9092,host2:9092`, optionally followed by librdkafka settings as `;key=value` pairs, for example `broker:9093;security.protocol=SASL_SSL;sasl.mechanism=PLAIN`. Settings: `FunctionalKit:Kafka:{Enabled, Required, GroupId, CreateTopics, DeadLetterTopics}`. Health check: `kafka` (tagged `ready`).

### JWT authentication

Not a connection string: `FunctionalKit.Authentication` turns on when `FunctionalKit:Jwt` (or the common `Jwt:Key` / `Jwt:Issuer` / `Jwt:Audience`, or `Authentication:Schemes:Bearer` from `dotnet user-jwts`) is set. Settings: `FunctionalKit:Jwt:{Enabled, Required, Authority, Audience, Issuer, SigningKey, RequireHttpsMetadata, RequireAuthenticatedUser, TokenLifetime, ClockSkew}`.

### Database

Whatever your EF Core provider accepts. You choose the provider in code, since FunctionalKit does not reference one:

```csharp
builder.AddFunctionalKitDbContext<AppDbContext>((o, cs) => o.UseNpgsql(cs));     // PostgreSQL
builder.AddFunctionalKitDbContext<AppDbContext>((o, cs) => o.UseSqlServer(cs));  // SQL Server
builder.AddFunctionalKitDbContext<AppDbContext>((o, cs) => o.UseSqlite(cs));     // SQLite
builder.AddFunctionalKitDbContext<ReportsDbContext>((o, cs) => o.UseNpgsql(cs), connectionName: "Reports");
```

This also registers `IUnitOfWork<AppDbContext>`, the repository factory and a database health check.

## Examples

`appsettings.Development.json`:

```json
{
  "ConnectionStrings": {
    "Default": "Host=localhost;Port=5432;Database=app;Username=postgres;Password=postgres",
    "Redis": "localhost:6379",
    "RabbitMQ": "amqp://guest:guest@localhost:5672"
  }
}
```

Docker Compose or Kubernetes, as environment variables:

```yaml
environment:
  ConnectionStrings__Default: Host=db;Database=app;Username=app;Password=${DB_PASSWORD}
  ConnectionStrings__Redis: redis://:${REDIS_PASSWORD}@redis:6379/0
  ConnectionStrings__RabbitMQ: amqp://app:${RABBIT_PASSWORD}@rabbitmq:5672
```

## Opting out

A connection string can be present for some other reason while you do not want FunctionalKit to use it:

```json
{
  "FunctionalKit": {
    "UseRedisWhenConfigured": false,
    "UseRabbitMqWhenConfigured": false
  }
}
```

## Making one mandatory

By default a missing Redis or RabbitMQ falls back to memory, which is what you want on a laptop and not what you want in production. Make them required per environment:

```bash
FunctionalKit__RequireRedis=true
FunctionalKit__RequireRabbitMq=true
```

Startup then fails if the connection string is missing. See [Going to production](production.md).
