using System.Diagnostics;
using System.Text.Json;

namespace FunctionalKit.Queue;

/// <summary>
/// A message ready to leave the process: its body as JSON and its envelope (id, correlation id, headers).
/// Transports send it as it is, so a message written to the outbox keeps its <see cref="MessageId"/> when it is
/// sent later.
/// </summary>
public sealed class TransportMessage
{
    /// <summary>Unique id of the message. Consumers use it to skip duplicates.</summary>
    public required Guid MessageId { get; init; }

    /// <summary>Queue or topic the message goes to, from <see cref="QueueNames.For"/>.</summary>
    public required string Destination { get; init; }

    /// <summary>Full name of the message's .NET type.</summary>
    public required string MessageType { get; init; }

    /// <summary>The message serialized as JSON.</summary>
    public required ReadOnlyMemory<byte> Body { get; init; }

    /// <summary>Id shared by every message caused by the same request, when known.</summary>
    public string? CorrelationId { get; init; }

    /// <summary>When the message was first published, in UTC.</summary>
    public DateTime SentAt { get; init; } = DateTime.UtcNow;

    /// <summary>Extra headers sent with the message.</summary>
    public IDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The original object, when the message has not left the process. The in-process queue uses it instead of
    /// reading <see cref="Body"/> again.
    /// </summary>
    public object? Instance { get; init; }

    /// <summary>
    /// Builds the envelope for <paramref name="message"/>: a new id, the correlation id of the message being consumed
    /// (or the current trace id), and the body as JSON.
    /// </summary>
    public static TransportMessage Create(object message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var type = message.GetType();
        return new TransportMessage
        {
            MessageId = Guid.CreateVersion7(),
            Destination = QueueNames.For(type),
            MessageType = type.FullName ?? type.Name,
            Body = JsonSerializer.SerializeToUtf8Bytes(message, type, MessageSerializer.Options),
            CorrelationId = MessageContext.Current?.CorrelationId ?? Activity.Current?.TraceId.ToHexString(),
            Instance = message
        };
    }
}

/// <summary>
/// Sends <see cref="TransportMessage"/>s to a broker. FunctionalKit ships an in-process transport, RabbitMQ and Kafka;
/// <see cref="IMessageBus"/> and the outbox both send through it.
/// </summary>
public interface IMessageTransport
{
    /// <summary>Short name shown in logs, for example <c>rabbitmq</c>.</summary>
    string Name { get; }

    /// <summary>Sends the message. Throws when the broker did not accept it.</summary>
    Task SendAsync(TransportMessage message, CancellationToken cancellationToken = default);
}

/// <summary>
/// The default <see cref="IMessageBus"/>: sends each message straight to the <see cref="IMessageTransport"/>.
/// FunctionalKit.Outbox replaces it with one that writes to the database first.
/// </summary>
public sealed class TransportMessageBus(IMessageTransport transport) : IMessageBus
{
    public Task PublishAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);
        return transport.SendAsync(TransportMessage.Create(message), cancellationToken);
    }
}

/// <summary>
/// JSON settings shared by every transport.
/// </summary>
public static class MessageSerializer
{
    /// <summary>camelCase JSON, as ASP.NET Core writes it.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Reads a message body as <paramref name="type"/>.</summary>
    public static object? Deserialize(ReadOnlySpan<byte> body, Type type) => JsonSerializer.Deserialize(body, type, Options);
}

/// <summary>
/// Header names used by FunctionalKit transports.
/// </summary>
public static class MessageHeaders
{
    public const string MessageId = "message-id";
    public const string CorrelationId = "correlation-id";
    public const string MessageType = "message-type";
    public const string SentAt = "sent-at";
    public const string TraceParent = "traceparent";
    public const string TraceState = "tracestate";
    public const string ExceptionType = "exception-type";
    public const string ExceptionMessage = "exception-message";
}

/// <summary>
/// What a consumer can know about the message it is handling. Inject it into a consumer.
/// </summary>
public interface IMessageContext
{
    /// <summary>The message's id, or null when the sender did not set one.</summary>
    Guid? MessageId { get; }

    /// <summary>Id shared by every message caused by the same request, when known.</summary>
    string? CorrelationId { get; }

    /// <summary>Queue or topic the message came from.</summary>
    string Destination { get; }

    /// <summary>Headers sent with the message.</summary>
    IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>1 for the first try, then 2, 3, ... for retries.</summary>
    int Attempt { get; }
}

/// <summary>
/// The envelope of a received message, filled in by the transport.
/// </summary>
public sealed class MessageContext : IMessageContext
{
    private static readonly AsyncLocal<MessageContext?> CurrentContext = new();

    /// <summary>The message being consumed on this async flow, if any.</summary>
    public static MessageContext? Current
    {
        get => CurrentContext.Value;
        internal set => CurrentContext.Value = value;
    }

    public Guid? MessageId { get; init; }
    public string? CorrelationId { get; init; }
    public string Destination { get; init; } = "";
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public int Attempt { get; internal set; } = 1;

    /// <summary>The envelope of a message that is sent and received in the same process.</summary>
    public static MessageContext From(TransportMessage message) => new()
    {
        MessageId = message.MessageId,
        CorrelationId = message.CorrelationId,
        Destination = message.Destination,
        Headers = new Dictionary<string, string>(message.Headers)
    };

    /// <summary>Reads the envelope from transport headers that use the <see cref="MessageHeaders"/> names.</summary>
    public static MessageContext From(string destination, IReadOnlyDictionary<string, string> headers, string? messageId = null,
        string? correlationId = null) => new()
    {
        MessageId = Guid.TryParse(messageId ?? headers.GetValueOrDefault(MessageHeaders.MessageId), out var id) ? id : null,
        CorrelationId = correlationId ?? headers.GetValueOrDefault(MessageHeaders.CorrelationId),
        Destination = destination,
        Headers = headers
    };

    internal MessageContext CopyFor(int attempt) => new()
    {
        MessageId = MessageId,
        CorrelationId = CorrelationId,
        Destination = Destination,
        Headers = Headers,
        Attempt = attempt
    };
}

/// <summary>
/// Runs around each consumer call, inside the consumer's dependency injection scope. FunctionalKit.Outbox uses one
/// to skip messages a consumer already handled. Register it as scoped or singleton.
/// </summary>
public interface IConsumeFilter
{
    Task InvokeAsync(ConsumeContext context, Func<Task> next);
}

/// <summary>
/// One consumer about to handle one message.
/// </summary>
public sealed class ConsumeContext
{
    internal ConsumeContext(IServiceProvider services, object message, Type consumerType, IMessageContext envelope,
        CancellationToken cancellationToken)
    {
        Services = services;
        Message = message;
        ConsumerType = consumerType;
        Envelope = envelope;
        CancellationToken = cancellationToken;
    }

    /// <summary>The consumer's scope.</summary>
    public IServiceProvider Services { get; }

    /// <summary>The message.</summary>
    public object Message { get; }

    /// <summary>The consumer's class.</summary>
    public Type ConsumerType { get; }

    /// <summary>The message's id, headers and attempt.</summary>
    public IMessageContext Envelope { get; }

    public CancellationToken CancellationToken { get; }
}

/// <summary>
/// The outcome of delivering a message to its consumers.
/// </summary>
/// <param name="Succeeded">True when every consumer handled the message (or had already handled it).</param>
/// <param name="Exception">The last error of the first consumer that still failed after every retry.</param>
public readonly record struct DispatchResult(bool Succeeded, Exception? Exception = null)
{
    public static DispatchResult Success => new(true);
}
