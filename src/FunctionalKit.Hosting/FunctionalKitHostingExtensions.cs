using System.Reflection;
using System.Runtime.CompilerServices;
using FunctionalKit.Configuration;
using FunctionalKit.Exceptions;
using FunctionalKit.Hosting;
using FunctionalKit.Queue;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Extensions;

/// <summary>
/// The zero-config entry point.
/// </summary>
public static class FunctionalKitHostingExtensions
{
    /// <summary>
    /// Sets up FunctionalKit from conventions, with no configuration required:
    /// <list type="bullet">
    /// <item>messenger, handlers and custom behaviors from the calling assembly (or <paramref name="assemblies"/>);</item>
    /// <item>logging, validation, caching and slow-query behaviors;</item>
    /// <item>a cache (HybridCache) in memory, plus Redis when <c>ConnectionStrings:Redis</c> is set (memory can be turned off with <c>FunctionalKit:Cache:Memory:Enabled</c>);</item>
    /// <item>an in-process queue, or RabbitMQ when <c>ConnectionStrings:RabbitMQ</c> is set;</item>
    /// <item>health checks for Redis and RabbitMQ when they are used;</item>
    /// <item>OpenTelemetry traces, metrics and logs, exported over OTLP when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set.</item>
    /// </list>
    /// Configuration is checked first: a typo in the <c>FunctionalKit</c> section, a value of the wrong type or a
    /// malformed connection string throws a <see cref="FunctionalKitConfigurationException"/> that says how to fix it.
    /// Override anything in the <c>FunctionalKit</c> configuration section or in <paramref name="configure"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IHostApplicationBuilder AddFunctionalKit(this IHostApplicationBuilder builder,
        Action<FunctionalKitHostingOptions>? configure = null,
        params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetCallingAssembly()];

        var context = ReadOptions(builder.Services, builder.Configuration, builder.Environment.ApplicationName,
            builder.Environment.EnvironmentName, configure);
        ShareHealthCheckSettings(builder.Configuration, context.Options.HealthChecks);

        AddFunctionalKit(context, assemblies);
        return builder;
    }

    /// <summary>
    /// Same as the <see cref="IHostApplicationBuilder"/> overload, for code that only has the service collection.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddFunctionalKit(this IServiceCollection services,
        IConfiguration configuration,
        Action<FunctionalKitHostingOptions>? configure = null,
        params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetCallingAssembly()];

        var context = ReadOptions(services, configuration, applicationName: null, environmentName: null, configure);
        AddFunctionalKit(context, assemblies);
        return services;
    }

    /// <summary>
    /// Binds the <c>FunctionalKit</c> section, runs the code delegate, then checks the result. Every problem
    /// found is reported in one <see cref="FunctionalKitConfigurationException"/>, so a bad configuration fails
    /// at startup with instructions instead of later with a confusing error.
    /// </summary>
    private static FunctionalKitModuleContext ReadOptions(IServiceCollection services, IConfiguration configuration,
        string? applicationName, string? environmentName, Action<FunctionalKitHostingOptions>? configure)
    {
        var modules = ModuleCatalog.Modules;
        var problems = ConfigurationValidator.CheckSection(configuration, modules);

        var options = new FunctionalKitHostingOptions();
        if (problems.Count == 0)
        {
            var section = configuration.GetSection(FunctionalKitHostingOptions.SectionName);
            section.Bind(options);
            foreach (var module in modules)
                if (module.SectionName is { } name && module.OptionsType is { } type)
                    section.GetSection(name).Bind(options.Module(type));
        }
        configure?.Invoke(options);

        var context = new FunctionalKitModuleContext(services, configuration, applicationName, environmentName, options);
        problems.AddRange(ConfigurationValidator.CheckOptions(options, configuration, modules, context));
        if (problems.Count > 0)
            throw new FunctionalKitConfigurationException(problems);
        return context;
    }

    /// <summary>
    /// Health check endpoints are mapped by FunctionalKit.AspNetCore, which only sees configuration. When the code
    /// delegate changed the health check settings, write them back so both packages agree.
    /// </summary>
    private static void ShareHealthCheckSettings(IConfiguration configuration, FunctionalKitHealthCheckOptions healthChecks)
    {
        const string prefix = FunctionalKitHostingOptions.SectionName + ":HealthChecks:";
        var enabled = healthChecks.Enabled ? "true" : "false";
        var configuredEnabled = configuration[prefix + "Enabled"] ?? "true";
        var configuredPath = configuration[prefix + "Path"] ?? "/health";
        if (string.Equals(configuredEnabled, enabled, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(configuredPath, healthChecks.Path, StringComparison.Ordinal))
            return;

        if (configuration is IConfigurationBuilder builder)
            builder.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [prefix + "Enabled"] = enabled,
                [prefix + "Path"] = healthChecks.Path
            });
    }

    private static void AddFunctionalKit(FunctionalKitModuleContext context, Assembly[] assemblies)
    {
        var services = context.Services;
        var configuration = context.Configuration;
        var applicationName = context.ApplicationName;
        var options = context.Options;
        var setup = new FunctionalKitSetup
        {
            ScannedAssemblies = assemblies.Select(a => a.GetName().Name ?? a.FullName ?? "?").Distinct().ToList()
        };
        var warnings = context.Warnings;
        var healthChecks = context.HealthChecks;

        // Cache (HybridCache): memory (L1) unless FunctionalKit:Cache:Memory:Enabled is false, Redis (L2) when configured.
        var redis = options.Behaviors.EnableCaching && options.UseRedisWhenConfigured
            ? ConfigurationValidator.FindConnectionString(configuration, RedisServiceCollectionExtensions.ConventionalNames)
            : null;
        var cache = options.Cache;
        if (options.Behaviors.EnableCaching && !cache.Memory.Enabled && redis is null)
        {
            warnings.Add($"{FunctionalKitHostingOptions.SectionName}:Cache:Memory:Enabled is false, but there is no Redis " +
                         $"connection string, so the memory cache stays on (it is the only cache). Set ConnectionStrings:Redis " +
                         $"to cache in Redis only.");
            cache = new FunctionalKitCacheOptions
            {
                Memory = new FunctionalKitMemoryCacheOptions { Enabled = true, Expiration = cache.Memory.Expiration }
            };
        }

        // Messaging and behaviors. Settings already registered by the application win.
        if (!services.Any(d => !d.IsKeyedService && d.ServiceType == typeof(BehaviorOptions)))
            services.AddSingleton(options.Behaviors);
        if (options.Behaviors.EnableCaching &&
            !services.Any(d => !d.IsKeyedService && d.ServiceType == typeof(FunctionalKitCacheOptions)))
            services.AddSingleton(cache);
        services.AddFunctionalKit(_ => { }, assemblies);

        if (options.Behaviors.EnableCaching)
        {
            if (redis is { } found)
            {
                services.AddFunctionalKitRedis(found.Value, options.RedisInstanceName ?? DefaultPrefix(applicationName));
                services.TryAddSingleton(_ => new RedisHealthCheck(found.Value));
                healthChecks.Add(new HealthCheckRegistration("redis",
                    sp => sp.GetRequiredService<RedisHealthCheck>(), failureStatus: null, tags: ["ready", "redis"], CheckTimeout));
            }
            var used = services.LastOrDefault(d => !d.IsKeyedService && d.ServiceType == typeof(FunctionalKitCacheOptions))
                ?.ImplementationInstance as FunctionalKitCacheOptions ?? cache;
            setup.Cache = redis is null ? "memory" : used.Memory.Enabled ? "memory + redis" : "redis";
        }

        // Queue: in-process by default, RabbitMQ when configured.
        if (options.EnableQueue)
        {
            if (!services.Any(d => !d.IsKeyedService && d.ServiceType == typeof(QueueOptions)))
                services.AddSingleton(options.Queue);
            services.AddFunctionalKitQueue(_ => { }, assemblies);

            var useRabbit = options.UseRabbitMqWhenConfigured && services.TryAddFunctionalKitRabbitMq(configuration);
            if (useRabbit)
                healthChecks.Add(new HealthCheckRegistration("rabbitmq",
                    sp => ActivatorUtilities.CreateInstance<RabbitMqHealthCheck>(sp), failureStatus: null,
                    tags: ["ready", "rabbitmq"], CheckTimeout));
            context.UseQueueTransport(useRabbit ? "rabbitmq" : "in-memory");
        }

        // Installed modules (MongoDB, Kafka, JWT, ...): each sets itself up when it finds its configuration.
        var modules = new Dictionary<string, string>();
        foreach (var module in ModuleCatalog.Modules)
            if (module.Register(context) is { } description)
                modules[module.Name] = description;
        setup.Modules = modules;
        warnings.AddRange(ModuleCatalog.MissingPackageHints(configuration, ModuleCatalog.Modules));

        setup.Queue = context.QueueTransport;
        if (setup.Queue == "in-memory" && context.IsProduction)
            warnings.Add("The queue is in-process, so messages still waiting are lost when the app stops and are " +
                         "not shared between instances. Set ConnectionStrings:RabbitMQ (environment variable " +
                         "ConnectionStrings__RabbitMQ=amqp://user:password@host:5672) to use RabbitMQ, or " +
                         "FunctionalKit:RequireRabbitMq=true to make it mandatory.");

        // Health checks: one per backing service in use. Databases add theirs in AddFunctionalKitDbContext.
        if (options.HealthChecks.Enabled)
        {
            var builder = services.AddHealthChecks();
            foreach (var registration in healthChecks)
                builder.Add(registration);
            setup.HealthChecks = healthChecks.Select(r => r.Name).ToList();
        }

        // OpenTelemetry: traces, metrics and logs; exported over OTLP when an endpoint is set.
        if (options.OpenTelemetry.Enabled)
            setup.OpenTelemetry = string.Equals(configuration["OTEL_SDK_DISABLED"], "true", StringComparison.OrdinalIgnoreCase)
                ? "off (OTEL_SDK_DISABLED)"
                : OpenTelemetrySetup.Add(services, configuration, applicationName, options.OpenTelemetry,
                    context.TracingSources, context.MetricNames);

        setup.Warnings = warnings.ToList();
        services.TryAddSingleton(setup);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SetupLogger>());
    }

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

    private static string? DefaultPrefix(string? applicationName) =>
        string.IsNullOrWhiteSpace(applicationName) ? null : applicationName + ":";

    private sealed class SetupLogger(FunctionalKitSetup setup, ILogger<FunctionalKitSetup> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            logger.LogInformation(
                "FunctionalKit ready: cache={Cache}, queue={Queue}, modules={Modules}, health checks={HealthChecks}, telemetry={Telemetry}, scanned={Assemblies}",
                setup.Cache, setup.Queue,
                setup.Modules.Count == 0 ? "none" : string.Join(", ", setup.Modules.Select(m => $"{m.Key} ({m.Value})")),
                setup.HealthChecks.Count == 0 ? "none" : string.Join(", ", setup.HealthChecks),
                setup.OpenTelemetry, string.Join(", ", setup.ScannedAssemblies));
            foreach (var warning in setup.Warnings)
                logger.LogWarning("FunctionalKit: {Warning}", warning);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
