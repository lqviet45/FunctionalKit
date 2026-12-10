namespace FunctionalKit.Integrations;

/// <summary>
/// Every integration's settings: the <c>FunctionalKit:Integrations</c> section, one entry per integration name.
/// <code>
/// "FunctionalKit": { "Integrations": {
///   "Weather": { "BaseUrl": "https://api.weather.com", "Auth": { "Type": "ApiKey", "Value": "..." } } } }
/// </code>
/// </summary>
public sealed class IntegrationsOptions : Dictionary<string, IntegrationOptions>
{
    /// <summary>Names are case-insensitive.</summary>
    public IntegrationsOptions() : base(StringComparer.OrdinalIgnoreCase)
    {
    }
}

/// <summary>
/// One integration's settings, read from <c>FunctionalKit:Integrations:{Name}</c>. All optional except
/// <see cref="BaseUrl"/> for HTTP integrations (which an <see cref="IntegrationAttribute"/> can give instead).
/// </summary>
public sealed class IntegrationOptions
{
    /// <summary>
    /// Base address of the third party's API, for example <c>https://api.example.com/v1/</c>. Request paths are
    /// relative to it. Required for HTTP integrations unless the class gives one with <see cref="IntegrationAttribute.BaseUrl"/>.
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>Time allowed for one attempt. Default 30 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Retries of transient failures (timeouts, 429, 5xx, connection errors).</summary>
    public IntegrationRetryOptions Retry { get; set; } = new();

    /// <summary>Stops calling a third party that keeps failing, so callers fail fast instead of waiting.</summary>
    public IntegrationCircuitBreakerOptions CircuitBreaker { get; set; } = new();

    /// <summary>How requests are authenticated. Default none.</summary>
    public IntegrationAuthOptions Auth { get; set; } = new();

    /// <summary>Headers added to every request, for example a partner code.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Retry settings for one integration.</summary>
public sealed class IntegrationRetryOptions
{
    /// <summary>Retries after the first attempt. Default 2; 0 turns retries off.</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>Delay before the first retry; it doubles each time, with jitter. Default 200 ms.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Also retry HTTP requests that are not idempotent (POST, PATCH) and carry no <c>Idempotency-Key</c> header.
    /// Default false: retrying a payment POST could charge twice.
    /// </summary>
    public bool RetryUnsafeMethods { get; set; }
}

/// <summary>Circuit breaker settings for one integration.</summary>
public sealed class IntegrationCircuitBreakerOptions
{
    /// <summary>Use a circuit breaker. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Share of failed calls, from 0 to 1, that opens the circuit. Default 0.5.</summary>
    public double FailureRatio { get; set; } = 0.5;

    /// <summary>Calls needed in <see cref="SamplingDuration"/> before the circuit can open. Default 10.</summary>
    public int MinimumThroughput { get; set; } = 10;

    /// <summary>Window in which failures are counted. Default 30 seconds.</summary>
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long the circuit stays open before one trial call. Default 30 seconds.</summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>How an HTTP integration authenticates.</summary>
public enum IntegrationAuthType
{
    /// <summary>No authentication, or done in code by overriding <c>PrepareRequestAsync</c>.</summary>
    None,

    /// <summary>An API key in a header (<see cref="IntegrationAuthOptions.Name"/>) or query parameter.</summary>
    ApiKey,

    /// <summary><c>Authorization: Bearer {Token}</c>.</summary>
    Bearer,

    /// <summary><c>Authorization: Basic base64(Username:Password)</c>.</summary>
    Basic,

    /// <summary>OAuth2 client credentials: a token from <see cref="IntegrationAuthOptions.TokenUrl"/>, cached until it expires.</summary>
    OAuth2
}

/// <summary>Where an API key goes.</summary>
public enum ApiKeyLocation
{
    /// <summary>In a request header. Default.</summary>
    Header,

    /// <summary>In the query string.</summary>
    Query
}

/// <summary>Authentication settings for one HTTP integration. Keep secrets in user secrets or environment variables.</summary>
public sealed class IntegrationAuthOptions
{
    /// <summary>The scheme. Default <see cref="IntegrationAuthType.None"/>.</summary>
    public IntegrationAuthType Type { get; set; }

    /// <summary>ApiKey: the key.</summary>
    public string? Value { get; set; }

    /// <summary>ApiKey: header or query parameter name. Default <c>X-Api-Key</c> (header) or <c>api_key</c> (query).</summary>
    public string? Name { get; set; }

    /// <summary>ApiKey: header (default) or query string.</summary>
    public ApiKeyLocation In { get; set; }

    /// <summary>Bearer: the token.</summary>
    public string? Token { get; set; }

    /// <summary>Basic: the user name.</summary>
    public string? Username { get; set; }

    /// <summary>Basic: the password.</summary>
    public string? Password { get; set; }

    /// <summary>OAuth2: the token endpoint, absolute or relative to <see cref="IntegrationOptions.BaseUrl"/>.</summary>
    public string? TokenUrl { get; set; }

    /// <summary>OAuth2: the client id.</summary>
    public string? ClientId { get; set; }

    /// <summary>OAuth2: the client secret.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>OAuth2: scopes, space-separated, if the provider needs them.</summary>
    public string? Scope { get; set; }
}
