using FunctionalKit.Hosting;
using FunctionalKit.Outbox;
using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers the outbox and inbox. With <c>AddFunctionalKit()</c> none of this is needed: installing
/// FunctionalKit.Outbox is enough.
/// </summary>
public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// Turns on the outbox for the only registered DbContext (or the one named in <see cref="OutboxOptions.DbContext"/>).
    /// <see cref="IMessageBus"/> becomes scoped: publish, then call <c>SaveChangesAsync()</c>.
    /// </summary>
    public static IServiceCollection AddFunctionalKitOutbox(this IServiceCollection services, Action<OutboxOptions>? configure = null)
    {
        var options = GetOrAddOptions(services);
        configure?.Invoke(options);

        services.AddFunctionalKitQueueCore();
        if (!services.Any(d => d.ServiceType == typeof(OutboxContextSelector)))
            services.AddSingleton(new OutboxContextSelector(services, options));
        services.TryAddSingleton<OutboxSignal>();
        services.Replace(ServiceDescriptor.Scoped<IMessageBus, OutboxMessageBus>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IDbContextOptionsConfiguration<>),
            typeof(OutboxDbContextOptionsConfiguration<>)));
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConsumeFilter, InboxFilter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, OutboxDispatcher>());
        return services;
    }

    /// <summary>
    /// Same as <see cref="AddFunctionalKitOutbox(IServiceCollection, Action{OutboxOptions}?)"/>, for
    /// <typeparamref name="TContext"/>. Use it when the application has more than one DbContext.
    /// </summary>
    public static IServiceCollection AddFunctionalKitOutbox<TContext>(this IServiceCollection services,
        Action<OutboxOptions>? configure = null)
        where TContext : DbContext =>
        services.AddFunctionalKitOutbox(options =>
        {
            options.DbContextType = typeof(TContext);
            configure?.Invoke(options);
        });

    internal static OutboxOptions GetOrAddOptions(IServiceCollection services)
    {
        if (services.FirstOrDefault(d => !d.IsKeyedService && d.ServiceType == typeof(OutboxOptions))?.ImplementationInstance
            is OutboxOptions existing)
            return existing;
        var options = new OutboxOptions();
        services.AddSingleton(options);
        return options;
    }
}

/// <summary>
/// <c>builder.AddFunctionalKit(o =&gt; o.Outbox(x =&gt; x.BatchSize = 500))</c>
/// </summary>
public static class OutboxHostingOptionsExtensions
{
    /// <summary>Changes the outbox settings in code, after the <c>FunctionalKit:Outbox</c> section is read.</summary>
    public static FunctionalKitHostingOptions Outbox(this FunctionalKitHostingOptions options, Action<OutboxOptions> configure)
    {
        configure(options.Module<OutboxOptions>());
        return options;
    }
}
