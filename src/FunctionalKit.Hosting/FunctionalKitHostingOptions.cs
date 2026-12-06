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
    /// Use Redis as the shared cache when <c>ConnectionStrings:Redis</c> is set. Default true.
    /// </summary>
    public bool UseRedisWhenConfigured { get; set; } = true;

    /// <summary>
    /// Use RabbitMQ for the queue when <c>ConnectionStrings:RabbitMQ</c> is set. Default true.
    /// </summary>
    public bool UseRabbitMqWhenConfigured { get; set; } = true;

    /// <summary>Prefix for Redis keys. Default: the application name followed by a colon.</summary>
    public string? RedisInstanceName { get; set; }
}

/// <summary>
/// What <c>AddFunctionalKit()</c> chose, logged once at startup and available from dependency injection.
/// </summary>
public sealed class FunctionalKitSetup
{
    /// <summary>"memory" or "memory + redis".</summary>
    public string Cache { get; internal set; } = "off";

    /// <summary>"off", "in-memory" or "rabbitmq".</summary>
    public string Queue { get; internal set; } = "off";

    /// <summary>Assemblies scanned for handlers and consumers.</summary>
    public IReadOnlyList<string> ScannedAssemblies { get; internal set; } = [];
}
