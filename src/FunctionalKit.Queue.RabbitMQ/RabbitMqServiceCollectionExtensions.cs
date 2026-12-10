using FunctionalKit.Queue;
using FunctionalKit.Queue.RabbitMQ;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers RabbitMQ as the transport for FunctionalKit.Queue.
/// </summary>
public static class RabbitMqServiceCollectionExtensions
{
    /// <summary>Connection string names tried, in order, by <see cref="FindRabbitMqConnectionString"/>.</summary>
    public static readonly IReadOnlyList<string> ConventionalNames = ["RabbitMQ", "Queue", "MessageBroker"];

    /// <summary>
    /// Uses RabbitMQ as the <see cref="IMessageTransport"/> behind <see cref="IMessageBus"/>. Call it before or after <c>AddFunctionalKitQueue</c>.
    /// </summary>
    public static IServiceCollection AddFunctionalKitRabbitMq(this IServiceCollection services, string connectionString,
        string? clientName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddFunctionalKitQueueCore();
        services.TryAddSingleton(new RabbitMqOptions { ConnectionString = connectionString, ClientName = clientName });
        services.TryAddSingleton<RabbitMqConnection>();
        services.TryAddSingleton<RabbitMqTransport>();
        services.Replace(ServiceDescriptor.Singleton<IMessageTransport>(sp => sp.GetRequiredService<RabbitMqTransport>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, RabbitMqConsumerService>());
        return services;
    }

    /// <summary>
    /// Uses RabbitMQ when <c>ConnectionStrings:RabbitMQ</c> (or <c>Queue</c>, <c>MessageBroker</c>) is set,
    /// and does nothing otherwise. Returns true when RabbitMQ was registered.
    /// </summary>
    public static bool TryAddFunctionalKitRabbitMq(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = FindRabbitMqConnectionString(configuration);
        if (connectionString is null)
            return false;

        services.AddFunctionalKitRabbitMq(connectionString);
        return true;
    }

    /// <summary>
    /// Returns the first non-empty connection string among <see cref="ConventionalNames"/>, or null.
    /// </summary>
    public static string? FindRabbitMqConnectionString(IConfiguration configuration) =>
        ConventionalNames
            .Select(configuration.GetConnectionString)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
