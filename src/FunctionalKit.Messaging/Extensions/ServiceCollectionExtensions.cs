using System.Reflection;
using System.Runtime.CompilerServices;
using FunctionalKit.Behaviors;
using FunctionalKit.Configuration;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;
using FunctionalKit.Exceptions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers FunctionalKit messaging: the messenger, handlers, and pipeline behaviors.
/// Every method is safe to call more than once.
/// </summary>
public static class ServiceCollectionExtensions
{
    private static readonly Type[] HandlerTypes =
    [
        typeof(IQueryHandler<,>),
        typeof(ICommandHandler<>),
        typeof(ICommandHandler<,>)
    ];

    private static readonly Type[] EnumerableTypes =
    [
        typeof(INotificationHandler<>),
        typeof(IQueryPipelineBehavior<,>),
        typeof(ICommandPipelineBehavior<>),
        typeof(ICommandPipelineBehavior<,>)
    ];

    /// <summary>
    /// Registers the messenger and scans the assemblies for handlers and custom pipeline behaviors.
    /// With no assemblies, the calling assembly is scanned. No built-in behaviors are added.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddFunctionalKit(this IServiceCollection services, params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetCallingAssembly()];

        return services.AddFunctionalKitCore(assemblies);
    }

    /// <summary>
    /// Registers the messenger, the built-in behaviors enabled in <paramref name="configure"/>,
    /// and the handlers and custom behaviors found in the assemblies (the calling assembly by default).
    /// Built-in behaviors run outside custom ones, in <see cref="BehaviorOptions.BehaviorOrder"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddFunctionalKit(this IServiceCollection services,
        Action<BehaviorOptions> configure,
        params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetCallingAssembly()];

        services.AddFunctionalKitBehaviors(configure);
        return services.AddFunctionalKitCore(assemblies);
    }

    /// <summary>
    /// Registers logging, validation and performance monitoring with default settings.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddFunctionalKitDefaults(this IServiceCollection services,
        params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetCallingAssembly()];

        return services.AddFunctionalKit(options =>
        {
            options.EnableLogging = true;
            options.EnableValidation = true;
            options.EnablePerformanceMonitoring = true;
            options.SlowQueryThresholdMs = 1000;
        }, assemblies);
    }

    /// <summary>
    /// Adds the built-in behaviors enabled in <paramref name="configure"/>, in <see cref="BehaviorOptions.BehaviorOrder"/>.
    /// </summary>
    public static IServiceCollection AddFunctionalKitBehaviors(this IServiceCollection services,
        Action<BehaviorOptions> configure)
    {
        var options = GetOrAddOptions(services);
        configure(options);

        var steps = new List<(int Order, bool Enabled, Action Register)>
        {
            (options.BehaviorOrder.Logging, options.EnableLogging, () => services.AddFunctionalKitLogging()),
            (options.BehaviorOrder.PerformanceMonitoring, options.EnablePerformanceMonitoring, () => services.AddFunctionalKitPerformanceMonitoring(options.SlowQueryThresholdMs)),
            (options.BehaviorOrder.Validation, options.EnableValidation, () => services.AddFunctionalKitValidation()),
            (options.BehaviorOrder.Caching, options.EnableCaching, () => services.AddFunctionalKitCaching()),
            (options.BehaviorOrder.Retry, options.EnableRetry, () => services.AddFunctionalKitRetry(options.MaxRetries, options.RetryDelay)),
            (options.BehaviorOrder.CircuitBreaker, options.EnableCircuitBreaker, () => services.AddFunctionalKitCircuitBreaker(options.CircuitBreaker.FailureThreshold, options.CircuitBreaker.CircuitOpenDuration)),
        };

        foreach (var step in steps.Where(s => s.Enabled).OrderBy(s => s.Order))
            step.Register();

        return services;
    }

    /// <summary>
    /// Adds logging behaviors for queries and commands.
    /// </summary>
    public static IServiceCollection AddFunctionalKitLogging(this IServiceCollection services)
    {
        AddBehavior(services, typeof(IQueryPipelineBehavior<,>), typeof(QueryLoggingBehavior<,>));
        AddBehavior(services, typeof(ICommandPipelineBehavior<>), typeof(CommandLoggingBehavior<>));
        AddBehavior(services, typeof(ICommandPipelineBehavior<,>), typeof(CommandLoggingBehavior<,>));
        return services;
    }

    /// <summary>
    /// Adds validation behaviors for requests that implement <see cref="IValidatable"/> or <see cref="IAsyncValidatable"/>.
    /// </summary>
    public static IServiceCollection AddFunctionalKitValidation(this IServiceCollection services)
    {
        AddBehavior(services, typeof(IQueryPipelineBehavior<,>), typeof(QueryValidationBehavior<,>));
        AddBehavior(services, typeof(IQueryPipelineBehavior<,>), typeof(QueryAsyncValidationBehavior<,>));
        AddBehavior(services, typeof(ICommandPipelineBehavior<>), typeof(CommandValidationBehavior<>));
        AddBehavior(services, typeof(ICommandPipelineBehavior<>), typeof(CommandAsyncValidationBehavior<>));
        AddBehavior(services, typeof(ICommandPipelineBehavior<,>), typeof(CommandValidationBehavior<,>));
        AddBehavior(services, typeof(ICommandPipelineBehavior<,>), typeof(CommandAsyncValidationBehavior<,>));
        return services;
    }

    /// <summary>
    /// Adds the caching behavior for queries that implement <see cref="ICacheable"/>, backed by HybridCache.
    /// Register an <c>IDistributedCache</c> (for example with FunctionalKit.Redis) to add a shared second level.
    /// </summary>
    public static IServiceCollection AddFunctionalKitCaching(this IServiceCollection services) =>
        services.AddFunctionalKitCaching(static _ => { });

    /// <summary>
    /// Adds the caching behavior for queries that implement <see cref="ICacheable"/>, backed by HybridCache, with
    /// cache settings such as <c>options.Memory.Enabled = false</c> (Redis only, no copy in memory).
    /// The settings also become HybridCache's default entry options, so they apply to code that injects
    /// <see cref="HybridCache"/> directly. Calling it again changes the same settings.
    /// </summary>
    public static IServiceCollection AddFunctionalKitCaching(this IServiceCollection services,
        Action<FunctionalKitCacheOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(GetOrAddCacheOptions(services));
        services.AddHybridCache();
        if (!services.Any(d => d.ServiceType == typeof(CacheDefaultsMarker)))
        {
            services.AddSingleton<CacheDefaultsMarker>();
            services.AddOptions<HybridCacheOptions>()
                .Configure<FunctionalKitCacheOptions>(static (hybrid, cache) =>
                    hybrid.DefaultEntryOptions = cache.ToDefaultEntryOptions(hybrid.DefaultEntryOptions));
        }
        AddBehavior(services, typeof(IQueryPipelineBehavior<,>), typeof(QueryCachingBehavior<,>));
        return services;
    }

    private sealed class CacheDefaultsMarker;

    private static FunctionalKitCacheOptions GetOrAddCacheOptions(IServiceCollection services)
    {
        if (services.FirstOrDefault(d => !d.IsKeyedService && d.ServiceType == typeof(FunctionalKitCacheOptions))?.ImplementationInstance
            is FunctionalKitCacheOptions existing)
            return existing;

        var options = new FunctionalKitCacheOptions();
        services.AddSingleton(options);
        return options;
    }

    /// <summary>
    /// Adds a behavior that logs queries slower than <paramref name="slowQueryThresholdMs"/>.
    /// </summary>
    public static IServiceCollection AddFunctionalKitPerformanceMonitoring(this IServiceCollection services,
        long slowQueryThresholdMs = 500)
    {
        GetOrAddOptions(services).SlowQueryThresholdMs = slowQueryThresholdMs;
        AddBehavior(services, typeof(IQueryPipelineBehavior<,>), typeof(QueryPerformanceBehavior<,>));
        return services;
    }

    /// <summary>
    /// Adds a behavior that retries failing queries.
    /// </summary>
    public static IServiceCollection AddFunctionalKitRetry(this IServiceCollection services, int maxRetries = 3,
        TimeSpan? delay = null)
    {
        var options = GetOrAddOptions(services);
        options.MaxRetries = maxRetries;
        options.RetryDelay = delay ?? TimeSpan.FromSeconds(1);
        AddBehavior(services, typeof(IQueryPipelineBehavior<,>), typeof(QueryRetryBehavior<,>));
        return services;
    }

    /// <summary>
    /// Adds a circuit breaker for queries, one circuit per query type.
    /// </summary>
    public static IServiceCollection AddFunctionalKitCircuitBreaker(this IServiceCollection services,
        int failureThreshold = 5,
        TimeSpan circuitOpenDuration = default)
    {
        if (circuitOpenDuration == default)
            circuitOpenDuration = TimeSpan.FromMinutes(1);

        var options = GetOrAddOptions(services);
        options.CircuitBreaker.FailureThreshold = failureThreshold;
        options.CircuitBreaker.CircuitOpenDuration = circuitOpenDuration;

        services.TryAddSingleton<CircuitBreakerState>();
        services.TryAddSingleton(sp => sp.GetRequiredService<BehaviorOptions>().CircuitBreaker);
        AddBehavior(services, typeof(IQueryPipelineBehavior<,>), typeof(QueryCircuitBreakerBehavior<,>));
        return services;
    }

    private static IServiceCollection AddFunctionalKitCore(this IServiceCollection services, Assembly[] assemblies)
    {
        GetOrAddOptions(services);
        services.TryAddScoped<IMessenger, Messenger>();

        foreach (var type in assemblies.Distinct().SelectMany(GetLoadableTypes))
        {
            if (!type.IsClass || type.IsAbstract || type.IsGenericTypeDefinition)
                continue;

            foreach (var interfaceType in type.GetInterfaces().Where(i => i.IsGenericType))
            {
                var definition = interfaceType.GetGenericTypeDefinition();

                if (HandlerTypes.Contains(definition))
                {
                    var existing = services.FirstOrDefault(d => !d.IsKeyedService && d.ServiceType == interfaceType);
                    if (existing is null)
                        services.AddScoped(interfaceType, type);
                    else if (existing.ImplementationType != type)
                        throw new MultipleHandlersFoundException(interfaceType.GetGenericArguments()[0], 2);
                }
                else if (EnumerableTypes.Contains(definition))
                {
                    services.TryAddEnumerable(ServiceDescriptor.Scoped(interfaceType, type));
                }
            }
        }

        return services;
    }

    private static void AddBehavior(IServiceCollection services, Type serviceType, Type implementationType) =>
        services.TryAddEnumerable(ServiceDescriptor.Scoped(serviceType, implementationType));

    private static BehaviorOptions GetOrAddOptions(IServiceCollection services)
    {
        if (services.FirstOrDefault(d => !d.IsKeyedService && d.ServiceType == typeof(BehaviorOptions))?.ImplementationInstance
            is BehaviorOptions existing)
            return existing;

        var options = new BehaviorOptions();
        services.AddSingleton(options);
        return options;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null)!;
        }
    }
}
