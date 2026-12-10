# Upgrading from 8.x

10.0 targets .NET 10 and splits the single `FunctionalKit` package into several. Namespaces did not change, so in most projects you only add package references.

| You used | Add package |
|---|---|
| `Optional`, `Result`, `Either`, `Validation`, extensions | `FunctionalKit` (as before) |
| `IMessenger`, handlers, behaviors, `AddFunctionalKit(...)` | `FunctionalKit.Messaging` |
| `IRepository`, `IUnitOfWork`, `AddUnitOfWork`, `GetPagedAsync` | `FunctionalKit.EntityFrameworkCore` |

Or replace the registration code with `FunctionalKit.Hosting` and `builder.AddFunctionalKit()`. See [Getting started](getting-started.md#option-2-add-it-to-an-existing-project).

## Behavior changes

- Pipeline behaviors now run for the request's real type. Before, behaviors with extra constraints (validation, caching, circuit breaker) were silently skipped; now they run as documented.
- Handler exceptions reach the caller unwrapped (no more `PipelineBehaviorException` around them). Notification handler failures are still wrapped.
- `Messenger` runs behaviors itself; `PipelineMessenger` is kept but marked obsolete.
- Query caching uses `HybridCache` instead of `IMemoryCache`, so Redis can be added without code changes. `Result` and `Optional` now serialize to JSON.
- Failed query results are no longer cached (10.0.1).
- `IUnitOfWork.Dispose()` no longer disposes the `DbContext`, which belongs to the DI scope. `SaveChangesAsync` and `GetPagedAsync` take a `CancellationToken`.
- `QueryPerformanceBehavior`, `QueryRetryBehavior` and `QueryCircuitBreakerBehavior` read their settings from `BehaviorOptions`; enabling performance monitoring or retry no longer fails at startup.
- `ValidationException.Errors` lists each error separately.

## 10.1

- `AddFunctionalKit()` checks configuration at startup. An unknown key in the `FunctionalKit` section, which used to be ignored, now stops startup. Fix the key it names.
- Health checks and OpenTelemetry are on by default. Turn them off with `FunctionalKit:HealthChecks:Enabled=false` and `FunctionalKit:OpenTelemetry:Enabled=false`.
