# Third-party integrations (FunctionalKit.Integrations)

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

```jsonc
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

## Error kinds

| Kind | From HTTP | Transient (retried) |
|---|---|---|
| `Validation` | 400, 422 | no |
| `Unauthorized` | 401, 403, OAuth2 token failure | no |
| `NotFound` | 404, 410 | no |
| `Conflict` | 409, 412 | no |
| `RateLimited` | 429 (waits for `Retry-After`, up to 30 s) | yes |
| `Timeout` | 408, attempt timeout | yes |
| `Unavailable` | 5xx, connection errors, open circuit (`Code = "circuit_open"`) | yes |
| `Rejected` | set by your mapping for a business "no" | no |
| `Unexpected` | an answer that is not the expected JSON, unmapped exceptions | no |

## All settings

```jsonc
"FunctionalKit": {
  "Integrations": {
    "Partner": {
      "BaseUrl": "https://api.partner.example/v1",   // required for HTTP integrations (or [Integration(BaseUrl = ...)])
      "Timeout": "00:00:30",                          // per attempt; 0 = none
      "Retry": { "MaxRetries": 2, "Delay": "00:00:00.200", "RetryUnsafeMethods": false },
      "CircuitBreaker": { "Enabled": true, "FailureRatio": 0.5, "MinimumThroughput": 10, "SamplingDuration": "00:00:30", "BreakDuration": "00:00:30" },
      "Auth": {
        "Type": "OAuth2",                             // None | ApiKey | Bearer | Basic | OAuth2
        "TokenUrl": "https://auth.partner.example/oauth/token",
        "ClientId": "...", "ClientSecret": "...", "Scope": "orders"
        // ApiKey: "Value", "Name" (default X-Api-Key / api_key), "In": "Header" | "Query"
        // Bearer: "Token"; Basic: "Username", "Password"
      },
      "Headers": { "X-Partner-Code": "shop" }
    }
  }
}
```

Keep secrets in `dotnet user-secrets` or environment variables, for example
`FunctionalKit__Integrations__Partner__Auth__ClientSecret=...`.

## Testing an integration

Send its `HttpClient` to a fake handler:

```csharp
services.AddHttpClient(IntegrationNames.HttpClientFor("Momo"))
        .ConfigurePrimaryHttpMessageHandler(() => new FakeHandler());
```

## Notes

- If the app also adds a resilience handler to every `HttpClient` (for example Aspire ServiceDefaults'
  `ConfigureHttpClientDefaults(b => b.AddStandardResilienceHandler())`), integration calls get two retry layers.
  Keep one of them.
- A class can opt out of discovery with `[SkipIntegrationDiscovery]` and be registered by hand.
