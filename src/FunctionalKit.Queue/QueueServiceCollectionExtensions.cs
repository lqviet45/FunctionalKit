using System.Reflection;
using System.Runtime.CompilerServices;
using FunctionalKit.Queue;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers FunctionalKit.Queue.
/// </summary>
public static class QueueServiceCollectionExtensions
{
    /// <summary>
    /// Registers the message bus and every <see cref="IMessageConsumer{TMessage}"/> in the assemblies
    /// (the calling assembly by default). Uses the in-process queue unless another transport is registered.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddFunctionalKitQueue(this IServiceCollection services, params Assembly[] assemblies)
        => services.AddFunctionalKitQueue(_ => { }, assemblies.Length == 0 ? [Assembly.GetCallingAssembly()] : assemblies);

    /// <summary>
    /// Same as <see cref="AddFunctionalKitQueue(IServiceCollection, Assembly[])"/>, with settings.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IServiceCollection AddFunctionalKitQueue(this IServiceCollection services,
        Action<QueueOptions> configure, params Assembly[] assemblies)
    {
        if (assemblies.Length == 0)
            assemblies = [Assembly.GetCallingAssembly()];

        configure(services.GetOrAddQueueOptions());
        var registry = services.GetOrAddQueueRegistry();

        services.AddFunctionalKitQueueCore();
        services.TryAddSingleton<IMessageTransport, InMemoryTransport>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, InMemoryQueueWorker>());

        foreach (var type in assemblies.Distinct().SelectMany(GetLoadableTypes))
        {
            if (!type.IsClass || type.IsAbstract || type.IsGenericTypeDefinition)
                continue;

            foreach (var interfaceType in type.GetInterfaces()
                         .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMessageConsumer<>)))
            {
                services.TryAddEnumerable(ServiceDescriptor.Scoped(interfaceType, type));
                registry.Add(interfaceType.GetGenericArguments()[0], type);
            }
        }

        return services;
    }

    /// <summary>
    /// Registers what every transport needs: options, the consumer registry, the dispatcher, <see cref="IMessageContext"/>
    /// and the default <see cref="IMessageBus"/>. Transports call this; it is safe to call more than once.
    /// </summary>
    public static IServiceCollection AddFunctionalKitQueueCore(this IServiceCollection services)
    {
        services.GetOrAddQueueOptions();
        services.GetOrAddQueueRegistry();
        services.TryAddSingleton<ConsumerDispatcher>();
        services.TryAddSingleton<IMessageBus, TransportMessageBus>();
        services.TryAddScoped<IMessageContext>(_ => MessageContext.Current ?? new MessageContext());
        return services;
    }

    /// <summary>
    /// Returns the <see cref="QueueOptions"/> instance registered in <paramref name="services"/>, adding it if needed.
    /// </summary>
    public static QueueOptions GetOrAddQueueOptions(this IServiceCollection services) => GetOrAdd<QueueOptions>(services);

    /// <summary>
    /// Returns the <see cref="QueueRegistry"/> instance registered in <paramref name="services"/>, adding it if needed.
    /// </summary>
    public static QueueRegistry GetOrAddQueueRegistry(this IServiceCollection services) => GetOrAdd<QueueRegistry>(services);

    private static T GetOrAdd<T>(IServiceCollection services) where T : class, new()
    {
        if (services.FirstOrDefault(d => !d.IsKeyedService && d.ServiceType == typeof(T))?.ImplementationInstance is T existing)
            return existing;

        var instance = new T();
        services.AddSingleton(instance);
        return instance;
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
