using FunctionalKit.Queue;
using FunctionalKit.Queue.Kafka;
using FunctionalKit.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers Kafka as the transport for FunctionalKit.Queue. With <c>AddFunctionalKit()</c> none of this is
/// needed: setting <c>ConnectionStrings:Kafka</c> is enough.
/// </summary>
public static class KafkaServiceCollectionExtensions
{
    /// <summary>
    /// Uses Kafka as the <see cref="IMessageTransport"/> behind <see cref="IMessageBus"/>. Call it before or after <c>AddFunctionalKitQueue</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">Bootstrap servers, then optional client settings after semicolons.</param>
    /// <param name="options">Settings; <see cref="KafkaOptions.GroupId"/> defaults to the process name.</param>
    public static IServiceCollection AddFunctionalKitKafka(this IServiceCollection services, string connectionString,
        KafkaOptions? options = null)
    {
        options ??= new KafkaOptions();
        options.GroupId ??= AppDomain.CurrentDomain.FriendlyName;

        services.AddFunctionalKitQueueCore();
        services.TryAddSingleton(KafkaConnectionSettings.Parse(connectionString));
        services.TryAddSingleton(options);
        services.TryAddSingleton<KafkaConnection>();
        services.TryAddSingleton<KafkaTransport>();
        services.Replace(ServiceDescriptor.Singleton<IMessageTransport>(sp => sp.GetRequiredService<KafkaTransport>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, KafkaConsumerService>());
        return services;
    }
}

/// <summary>
/// <c>builder.AddFunctionalKit(o =&gt; o.Kafka(k =&gt; k.GroupId = "orders"))</c>
/// </summary>
public static class KafkaHostingOptionsExtensions
{
    /// <summary>Changes the Kafka settings in code, after the <c>FunctionalKit:Kafka</c> section is read.</summary>
    public static FunctionalKitHostingOptions Kafka(this FunctionalKitHostingOptions options, Action<KafkaOptions> configure)
    {
        configure(options.Module<KafkaOptions>());
        return options;
    }
}
