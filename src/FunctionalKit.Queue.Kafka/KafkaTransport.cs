using System.Diagnostics;
using System.Text;
using Confluent.Kafka;

namespace FunctionalKit.Queue.Kafka;

/// <summary>
/// Sends messages as JSON to the topic named by <see cref="QueueNames.For"/>, with the message id, correlation id,
/// type and trace context in headers.
/// </summary>
public sealed class KafkaTransport(KafkaConnection connection) : IMessageTransport
{
    /// <summary>Name of the <see cref="ActivitySource"/> for publish and receive spans.</summary>
    public const string ActivitySourceName = "FunctionalKit.Queue.Kafka";

    internal static readonly ActivitySource Source = new(ActivitySourceName,
        typeof(KafkaTransport).Assembly.GetName().Version?.ToString());

    internal const string TypeHeader = MessageHeaders.MessageType;
    internal const string TraceParentHeader = MessageHeaders.TraceParent;
    internal const string TraceStateHeader = MessageHeaders.TraceState;

    public string Name => "kafka";

    public async Task SendAsync(TransportMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var topic = message.Destination;
        await connection.EnsureTopicsAsync([topic]).ConfigureAwait(false);

        using var activity = Source.StartActivity($"publish {topic}", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", topic);
        activity?.SetTag("messaging.message.id", message.MessageId.ToString());

        var headers = new Headers
        {
            { "content-type", "application/json"u8.ToArray() },
            { TypeHeader, Encoding.UTF8.GetBytes(message.MessageType) },
            { MessageHeaders.MessageId, Encoding.ASCII.GetBytes(message.MessageId.ToString()) },
            { MessageHeaders.SentAt, Encoding.ASCII.GetBytes(message.SentAt.ToString("O")) }
        };
        if (message.CorrelationId is { } correlation)
            headers.Add(MessageHeaders.CorrelationId, Encoding.UTF8.GetBytes(correlation));
        foreach (var (key, value) in message.Headers)
            if (key is not MessageHeaders.TraceParent and not MessageHeaders.TraceState)
                headers.Add(key, Encoding.UTF8.GetBytes(value));
        AddTraceContext(headers, Activity.Current);

        await connection.Producer.ProduceAsync(topic, new Message<Null, byte[]>
        {
            Value = message.Body.ToArray(),
            Headers = headers
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the envelope back from the headers of a consumed message.</summary>
    internal static MessageContext ReadEnvelope(string topic, Headers? headers)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (headers is not null)
            foreach (var header in headers)
                values[header.Key] = Encoding.UTF8.GetString(header.GetValueBytes());
        return MessageContext.From(topic, values);
    }

    internal static void AddTraceContext(Headers headers, Activity? activity)
    {
        if (activity is null)
            return;
        headers.Add(TraceParentHeader, Encoding.ASCII.GetBytes(activity.Id!));
        if (!string.IsNullOrEmpty(activity.TraceStateString))
            headers.Add(TraceStateHeader, Encoding.ASCII.GetBytes(activity.TraceStateString));
    }

    internal static ActivityContext ReadTraceContext(Headers? headers)
    {
        if (headers is null || !headers.TryGetLastBytes(TraceParentHeader, out var parent))
            return default;
        string? state = headers.TryGetLastBytes(TraceStateHeader, out var s) ? Encoding.ASCII.GetString(s) : null;
        return ActivityContext.TryParse(Encoding.ASCII.GetString(parent), state, isRemote: true, out var context)
            ? context
            : default;
    }
}
