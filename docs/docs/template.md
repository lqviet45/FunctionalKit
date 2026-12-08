# The project template

`FunctionalKit.Templates` adds a `dotnet new` template for an ASP.NET Core minimal API that uses every FunctionalKit package.

```bash
dotnet new install FunctionalKit.Templates
dotnet new functionalkit-api -n MyShop.Api
```

| Option | Default | Meaning |
|---|---|---|
| `-n`, `--name` | folder name | Project and namespace name |
| `--HttpPort` | `5080` | Port used by `dotnet run` |
| `--FunctionalKitVersion` | the template's own version | Version of the FunctionalKit packages referenced |

To update the template later: `dotnet new install FunctionalKit.Templates` again (or `dotnet new update`).

## What you get

| File | Contents |
|---|---|
| `Program.cs` | `AddFunctionalKit()`, `AddFunctionalKitAspNetCore()`, an EF Core `DbContext` on Postgres, `UseFunctionalKit()`, the endpoints |
| `Todos/` | An entity, a cached query (`ICacheable`), a validated command (`IValidatable`), a queue message and its consumer |
| `appsettings.Development.json` | Three connection strings (`Default`, `Redis`, `RabbitMQ`) and `OTEL_EXPORTER_OTLP_ENDPOINT`. This is the only configuration. |
| `docker-compose.yml` | Postgres 17, Redis 7, RabbitMQ 4 with its management UI, and the Aspire dashboard for telemetry |

Local addresses after `docker compose up -d`:

| Service | Address |
|---|---|
| API | http://localhost:5080 |
| Telemetry dashboard | http://localhost:18888 |
| RabbitMQ management | http://localhost:15672 (guest / guest) |

Tables are created on first run in Development with `EnsureCreated`. Switch to EF Core migrations before production.

## Running without Docker

Remove the `Redis` and `RabbitMQ` lines from `appsettings.Development.json`: the app falls back to the in-memory cache and the in-process queue. The database is still needed, because the template's handlers use it.
