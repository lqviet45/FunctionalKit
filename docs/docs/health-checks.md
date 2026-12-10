# Health checks

Health checks are on by default. FunctionalKit registers a check for each backing service it uses, and `app.UseFunctionalKit()` (package `FunctionalKit.AspNetCore`) serves them.

## What is checked

| Check | Registered by | Tags |
|---|---|---|
| `redis` | `AddFunctionalKit()`, when Redis is used | `ready`, `redis` |
| `rabbitmq` | `AddFunctionalKit()`, when RabbitMQ is used | `ready`, `rabbitmq` |
| `{ContextName}`, for example `AppDbContext` | `AddFunctionalKitDbContext<T>()` | `ready`, `database` |

Each FunctionalKit check times out after 5 seconds.

## Endpoints

| Endpoint | Runs | Use for |
|---|---|---|
| `/health/live` | no checks: answers while the process runs | liveness probe |
| `/health/ready` | checks tagged `ready` | readiness probe, load balancer |
| `/health` | every check, yours included | people, dashboards |

The response is JSON:

```json
{
  "status": "Healthy",
  "totalDurationMs": 12.4,
  "checks": {
    "redis": { "status": "Healthy", "durationMs": 3.1, "description": null, "tags": [ "ready", "redis" ] },
    "AppDbContext": { "status": "Healthy", "durationMs": 9.8, "description": null, "tags": [ "ready", "database" ] }
  }
}
```

Exception details are left out of the response, since they can contain host names or credentials. They are logged instead. A failing check returns HTTP 503.

## Kubernetes

```yaml
livenessProbe:
  httpGet: { path: /health/live, port: 8080 }
readinessProbe:
  httpGet: { path: /health/ready, port: 8080 }
```

## Adding your own

```csharp
builder.Services.AddHealthChecks()
    .AddCheck("payments-api", () => HealthCheckResult.Healthy(), tags: ["ready"]);
```

Tag it `ready` to include it in `/health/ready`; without the tag it only appears in `/health`.

## Settings

```json
{ "FunctionalKit": { "HealthChecks": { "Enabled": true, "Path": "/health" } } }
```

`Enabled: false` registers no checks and serves no endpoints. Health check requests are never traced by OpenTelemetry, so probes do not flood your traces.
