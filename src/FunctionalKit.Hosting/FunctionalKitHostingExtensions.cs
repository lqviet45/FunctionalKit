using System.Reflection;
using System.Runtime.CompilerServices;
using FunctionalKit.Configuration;
using FunctionalKit.Hosting;
using FunctionalKit.Queue;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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
    /// <item>an in-memory cache, plus Redis when <c>ConnectionStrings:Redis</c> is set;</item>
    /// <item>an in-process queue, or RabbitMQ when <c>ConnectionStrings:RabbitMQ</c> is set.</item>
    /// </list>
    /// Override anything in the <c>FunctionalKit</c> configuration section or in <paramref name="configure"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IHostApplicationBuilder AddFunctionalKit(this IHostApplicationBuilder builder,
        Action<FunctionalKitHostingOptions>? configure = null,
        params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetCallingAssembly()];

        var options = new FunctionalKitHostingOptions();
        builder.Configuration.GetSection(FunctionalKitHostingOptions.SectionName).Bind(options);
        configure?.Invoke(options);

        AddFunctionalKit(builder.Services, builder.Configuration, builder.Environment.ApplicationName, options, assemblies);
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

        var options = new FunctionalKitHostingOptions();
        configuration.GetSection(FunctionalKitHostingOptions.SectionName).Bind(options);
        configure?.Invoke(options);

        AddFunctionalKit(services, configuration, applicationName: null, options, assemblies);
        return services;
    }

    private static void AddFunctionalKit(IServiceCollection services, IConfiguration configuration,
        string? applicationName, FunctionalKitHostingOptions options, Assembly[] assemblies)
    {
        var setup = new FunctionalKitSetup
        {
            ScannedAssemblies = assemblies.Select(a => a.GetName().Name ?? a.FullName ?? "?").Distinct().ToList()
        };

        // Messaging and behaviors. Settings already registered by the application win.
        if (!services.Any(d => !d.IsKeyedService && d.ServiceType == typeof(BehaviorOptions)))
            services.AddSingleton(options.Behaviors);
        services.AddFunctionalKit(_ => { }, assemblies);

        // Cache: memory always (HybridCache), Redis as a second level when configured.
        if (options.Behaviors.EnableCaching)
        {
            var useRedis = options.UseRedisWhenConfigured &&
                           services.TryAddFunctionalKitRedis(configuration, options.RedisInstanceName ?? DefaultPrefix(applicationName));
            setup.Cache = useRedis ? "memory + redis" : "memory";
        }

        // Queue: in-process by default, RabbitMQ when configured.
        if (options.EnableQueue)
        {
            if (!services.Any(d => !d.IsKeyedService && d.ServiceType == typeof(QueueOptions)))
                services.AddSingleton(options.Queue);
            services.AddFunctionalKitQueue(_ => { }, assemblies);

            var useRabbit = options.UseRabbitMqWhenConfigured && services.TryAddFunctionalKitRabbitMq(configuration);
            setup.Queue = useRabbit ? "rabbitmq" : "in-memory";
        }

        services.TryAddSingleton(setup);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, SetupLogger>());
    }

    private static string? DefaultPrefix(string? applicationName) =>
        string.IsNullOrWhiteSpace(applicationName) ? null : applicationName + ":";

    private sealed class SetupLogger(FunctionalKitSetup setup, ILogger<FunctionalKitSetup> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            logger.LogInformation("FunctionalKit ready: cache={Cache}, queue={Queue}, scanned={Assemblies}",
                setup.Cache, setup.Queue, string.Join(", ", setup.ScannedAssemblies));
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
