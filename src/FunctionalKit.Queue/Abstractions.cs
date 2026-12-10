using System.Reflection;

namespace FunctionalKit.Queue;

/// <summary>
/// Sends messages to a queue. Messages go through the <see cref="IMessageTransport"/>: in-process by default,
/// RabbitMQ or Kafka when configured, without any change to the code that publishes. With FunctionalKit.Outbox
/// installed, publishing writes the message to the database instead and it is sent after <c>SaveChanges</c>.
/// </summary>
public interface IMessageBus
{
    /// <summary>
    /// Queues <paramref name="message"/> for every <see cref="IMessageConsumer{TMessage}"/> of its type.
    /// </summary>
    Task PublishAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : class;
}

/// <summary>
/// Handles messages of one type taken from the queue. Consumers are found by assembly scanning
/// and run in their own dependency injection scope.
/// </summary>
public interface IMessageConsumer<in TMessage>
    where TMessage : class
{
    Task ConsumeAsync(TMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// Sets the queue name for a message type. Without it, the queue is named after the type.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class QueueNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// Settings shared by every queue transport. Bound from the <c>FunctionalKit:Queue</c> configuration
/// section when using FunctionalKit.Hosting.
/// </summary>
public sealed class QueueOptions
{
    /// <summary>Times a failing consumer is retried before the message is given up on. Default 3.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>Delay before the first retry; later retries wait longer. Default 1 second.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Messages processed at the same time by the in-process queue. Default 1.</summary>
    public int MaxConcurrency { get; set; } = 1;

    /// <summary>Messages a RabbitMQ consumer may hold unacknowledged. Default 10.</summary>
    public ushort PrefetchCount { get; set; } = 10;

    /// <summary>
    /// When a consumer still fails after every retry, copy the message to <c>{queue}.dead-letter</c> (RabbitMQ)
    /// instead of dropping it. Default true.
    /// </summary>
    public bool DeadLetterQueues { get; set; } = true;
}

/// <summary>
/// Queue names used for message types.
/// </summary>
public static class QueueNames
{
    /// <summary>Returns the <see cref="QueueNameAttribute"/> name, or the type's name.</summary>
    public static string For(Type messageType) =>
        messageType.GetCustomAttribute<QueueNameAttribute>()?.Name ?? messageType.Name;
}

/// <summary>
/// The message types that have at least one consumer, and their consumers, filled in by <c>AddFunctionalKitQueue</c>.
/// </summary>
public sealed class QueueRegistry
{
    private readonly HashSet<Type> _messageTypes = [];
    private readonly Dictionary<Type, List<Type>> _consumers = [];

    public IReadOnlyCollection<Type> MessageTypes => _messageTypes;

    public void Add(Type messageType) => _messageTypes.Add(messageType);

    /// <summary>Records that <paramref name="consumerType"/> handles <paramref name="messageType"/>.</summary>
    public void Add(Type messageType, Type consumerType)
    {
        _messageTypes.Add(messageType);
        if (!_consumers.TryGetValue(messageType, out var list))
            _consumers[messageType] = list = [];
        if (!list.Contains(consumerType))
            list.Add(consumerType);
    }

    /// <summary>The consumers found for <paramref name="messageType"/>, in registration order.</summary>
    public IReadOnlyList<Type> ConsumersFor(Type messageType) =>
        _consumers.TryGetValue(messageType, out var list) ? list : [];

    /// <summary>The message type consumed from <paramref name="destination"/>, or null.</summary>
    public Type? MessageTypeFor(string destination) =>
        _messageTypes.FirstOrDefault(t => string.Equals(QueueNames.For(t), destination, StringComparison.Ordinal));
}
