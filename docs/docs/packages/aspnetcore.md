# FunctionalKit.AspNetCore

```bash
dotnet add package FunctionalKit.AspNetCore
```

Turns FunctionalKit types into HTTP responses and serves the health checks. Namespaces: `FunctionalKit.AspNetCore`, `FunctionalKit.Extensions`.

## Setup

```csharp
builder.Services.AddFunctionalKitAspNetCore();   // ProblemDetails, exception handler, request tracing

var app = builder.Build();
app.UseFunctionalKit();                          // exception handler, status pages, /health endpoints
```

## Results to HTTP

| Value | Method | Response |
|---|---|---|
| `Result<T>` | `ToHttpResult()` | 200 with the value, or 400 ProblemDetails with the error (status configurable) |
| `Result<T>` | `ToCreatedResult(v => $"/items/{v.Id}")` | 201 with a `Location` header, or 400 |
| `Result<T, TError>` | `ToHttpResult(error => ...)` | 200, or what you return for the error |
| `Optional<T>` | `ToHttpResult()` | 200, or 404 ProblemDetails |
| `Validation<T>` | `ToHttpResult()` | 200, or 400 validation ProblemDetails listing every error |

They also work on `Task<Result<T>>` and `Task<Optional<T>>`:

```csharp
app.MapGet("/todos/{id:int}", async (int id, IMessenger messenger) =>
    (await messenger.QueryAsync(new GetTodo(id))).ToHttpResult(StatusCodes.Status404NotFound));
```

## Exceptions

`UseFunctionalKit()` maps FunctionalKit exceptions to ProblemDetails:

| Exception | Status |
|---|---|
| `ValidationException` (from `IValidatable`) | 400, with each error under `request` |
| `CircuitBreakerOpenException` | 503 |

Other exceptions go to the next handler, so your own `IExceptionHandler` still runs.

## Health endpoints

`/health`, `/health/ready` and `/health/live`. See [Health checks](../health-checks.md).
