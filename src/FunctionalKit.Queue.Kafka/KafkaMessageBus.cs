using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;

namespace FunctionalKit.Queue.Kafka;

/// <summary>
/// Publishes messages as JSON to the topic named by <see cref="QueueNames.For"/>, carrying the trace context
/// in a <c>traceparent</c> header.
/// </summary>
public sealed class KafkaMessageBus(KafkaConnection connection) : IMessageBus
{
    /// <summary>Name of the <see cref="ActivitySource"/> for publish and receive spans.</summary>
    public const string ActivitySourceName = "FunctionalKit.Queue.Kafka";

    internal static readonly ActivitySource Source = new(ActivitySourceName,
        typeof(KafkaMessageBus).Assembly.GetName().Version?.ToString());

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal const string TypeHeader = "message-type";
    internal const string TraceParentHeader = "traceparent";
    internal const string TraceStateHeader = "tracestate";

    public async Task PublishAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        var messageType = message.GetType();
        var topic = QueueNames.For(messageType);
        await connection.EnsureTopicsAsync([topic]).ConfigureAwait(false);

        using var activity = Source.StartActivity($"publish {topic}", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", topic);

        var headers = new Headers
        {
            { "content-type", "application/json"u8.ToArray() },
            { TypeHeader, Encoding.UTF8.GetBytes(messageType.FullName ?? messageType.Name) }
        };
        AddTraceContext(headers, Activity.Current);

        await connection.Producer.ProduceAsync(topic, new Message<Null, byte[]>
        {
            Value = JsonSerializer.SerializeToUtf8Bytes(message, messageType, JsonOptions),
            Headers = headers
        }, cancellationToken).ConfigureAwait(false);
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
