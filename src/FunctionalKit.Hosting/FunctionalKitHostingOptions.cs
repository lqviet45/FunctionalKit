using FunctionalKit.Configuration;
using FunctionalKit.Queue;

namespace FunctionalKit.Hosting;

/// <summary>
/// Everything <c>AddFunctionalKit()</c> can be told. All of it is optional: the defaults are meant to run
/// a new project with no configuration at all. Values are read from the <c>FunctionalKit</c> section of
/// appsettings.json (or environment variables such as <c>FunctionalKit__Behaviors__EnableRetry=true</c>),
/// then the code delegate passed to <c>AddFunctionalKit</c> runs last.
/// </summary>
public sealed class FunctionalKitHostingOptions
{
    /// <summary>Configuration section read by <c>AddFunctionalKit()</c>.</summary>
    public const string SectionName = "FunctionalKit";

    /// <summary>
    /// Pipeline behaviors. Defaults: logging, validation, caching and slow-query logging on; retry and circuit breaker off.
    /// </summary>
    public BehaviorOptions Behaviors { get; set; } = new()
    {
        EnableLogging = true,
        EnableValidation = true,
        EnableCaching = true,
        EnablePerformanceMonitoring = true
    };

    /// <summary>Register the message queue and its consumers. Default true.</summary>
    public bool EnableQueue { get; set; } = true;

    /// <summary>Queue retry and concurrency settings.</summary>
    public QueueOptions Queue { get; set; } = new();

    /// <summary>
    /// Cache settings (section <c>FunctionalKit:Cache</c>), for example <c>Memory:Enabled = false</c> to cache in
    /// Redis only, with no copy in the memory of each instance.
    /// </summary>
    public FunctionalKitCacheOptions Cache { get; set; } = new();

    /// <summary>
    /// Use Redis as the shared cache when <c>ConnectionStrings:Redis</c> is set. Default true.
    /// </summary>
    public bool UseRedisWhenConfigured { get; set; } = true;

    /// <summary>
    /// Use RabbitMQ for the queue when <c>ConnectionStrings:RabbitMQ</c> is set. Default true.
    /// </summary>
    public bool UseRabbitMqWhenConfigured { get; set; } = true;

    /// <summary>Prefix for Redis keys. Default: the application name followed by a colon.</summary>
    public string? RedisInstanceName { get; set; }

    /// <summary>
    /// Fail at startup when no Redis connection string is found, instead of quietly using the in-memory cache.
    /// Turn it on for environments where Redis must be there, such as production. Default false.
    /// </summary>
    public bool RequireRedis { get; set; }

    /// <summary>
    /// Fail at startup when no RabbitMQ connection string is found, instead of quietly using the in-process queue.
    /// Default false.
    /// </summary>
    public bool RequireRabbitMq { get; set; }

    /// <summary>Health checks for Redis, RabbitMQ and databases, on by default.</summary>
    public FunctionalKitHealthCheckOptions HealthChecks { get; set; } = new();

    /// <summary>OpenTelemetry traces, metrics and logs, on by default.</summary>
    public FunctionalKitOpenTelemetryOptions OpenTelemetry { get; set; } = new();

    private readonly Dictionary<Type, object> _modules = [];

    /// <summary>
    /// Settings of an installed module, such as <c>MongoDbOptions</c> from FunctionalKit.MongoDB, bound from its
    /// section (for example <c>FunctionalKit:MongoDB</c>). Module packages add shortcuts such as
    /// <c>options.MongoDB(m =&gt; ...)</c>.
    /// </summary>
    public T Module<T>() where T : class, new()
    {
        if (!_modules.TryGetValue(typeof(T), out var value))
            _modules[typeof(T)] = value = new T();
        return (T)value;
    }

    internal object Module(Type type)
    {
        if (!_modules.TryGetValue(type, out var value))
            _modules[type] = value = Activator.CreateInstance(type)!;
        return value;
    }
}

/// <summary>
/// Health check settings. With health checks on, <c>AddFunctionalKit()</c> registers a check for each backing
/// service it uses (Redis, RabbitMQ) and <c>AddFunctionalKitDbContext</c> one for each database, and
/// <c>app.UseFunctionalKit()</c> (FunctionalKit.AspNetCore) serves them over HTTP.
/// </summary>
public sealed class FunctionalKitHealthCheckOptions
{
    /// <summary>Register health checks and serve the endpoints. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Base path of the endpoints. Default <c>/health</c>, which serves <c>/health</c> (every check),
    /// <c>/health/ready</c> (every check) and <c>/health/live</c> (no checks: the process is up).
    /// </summary>
    public string Path { get; set; } = "/health";
}

/// <summary>
/// OpenTelemetry settings. With OpenTelemetry on, traces, metrics and logs are collected for ASP.NET Core
/// (with FunctionalKit.AspNetCore), HttpClient, the .NET runtime, RabbitMQ, Npgsql and FunctionalKit's own
/// messaging and queue. They are exported over OTLP once an endpoint is set, either here or with the standard
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> variable; the standard <c>OTEL_*</c> variables all apply.
/// </summary>
public sealed class FunctionalKitOpenTelemetryOptions
{
    /// <summary>Collect traces, metrics and logs. Default true. <c>OTEL_SDK_DISABLED=true</c> also turns it off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Service name in telemetry. Default: <c>OTEL_SERVICE_NAME</c>, else the application name.</summary>
    public string? ServiceName { get; set; }

    /// <summary>
    /// OTLP endpoint, for example <c>http://localhost:4317</c>. Default: <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>.
    /// With neither set, telemetry is collected but not exported.
    /// </summary>
    public string? OtlpEndpoint { get; set; }
}

/// <summary>
/// What <c>AddFunctionalKit()</c> chose, logged once at startup and available from dependency injection.
/// </summary>
public sealed class FunctionalKitSetup
{
    /// <summary>"off", "memory", "memory + redis", or "redis" (memory turned off with <c>FunctionalKit:Cache:Memory:Enabled</c>).</summary>
    public string Cache { get; internal set; } = "off";

    /// <summary>"off", "in-memory", "rabbitmq", or a module's transport such as "kafka".</summary>
    public string Queue { get; internal set; } = "off";

    /// <summary>Assemblies scanned for handlers and consumers.</summary>
    public IReadOnlyList<string> ScannedAssemblies { get; internal set; } = [];

    /// <summary>Health checks registered by <c>AddFunctionalKit()</c>, or empty when health checks are off.</summary>
    public IReadOnlyList<string> HealthChecks { get; internal set; } = [];

    /// <summary>"off", "on (not exported)" or "otlp &lt;endpoint&gt;".</summary>
    public string OpenTelemetry { get; internal set; } = "off";

    /// <summary>Installed modules that set something up, with what they set up, for example <c>mongodb: app @ localhost:27017</c>.</summary>
    public IReadOnlyDictionary<string, string> Modules { get; internal set; } = new Dictionary<string, string>();

    /// <summary>Things that work but are probably not what you want, logged as warnings at startup.</summary>
    public IReadOnlyList<string> Warnings { get; internal set; } = [];
}
