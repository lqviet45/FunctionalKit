using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using RabbitMQ.Client;

namespace FunctionalKit.Queue.RabbitMQ;

/// <summary>
/// Sends messages as JSON to a durable queue named by <see cref="QueueNames.For"/>, with the message id,
/// correlation id, type and trace context in the message properties.
/// </summary>
public sealed class RabbitMqTransport : IMessageTransport, IAsyncDisposable
{
    /// <summary>Name of the <see cref="ActivitySource"/> for publish spans.</summary>
    public const string ActivitySourceName = "FunctionalKit.Queue.RabbitMQ";

    internal static readonly ActivitySource Source = new(ActivitySourceName,
        typeof(RabbitMqTransport).Assembly.GetName().Version?.ToString());

    private readonly RabbitMqConnection _connection;
    private readonly SemaphoreSlim _publishLock = new(1, 1);
    private readonly ConcurrentDictionary<string, bool> _declared = new();
    private IChannel? _channel;

    public RabbitMqTransport(RabbitMqConnection connection)
    {
        _connection = connection;
    }

    public string Name => "rabbitmq";

    public async Task SendAsync(TransportMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var activity = Source.StartActivity($"publish {message.Destination}", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", message.Destination);
        activity?.SetTag("messaging.message.id", message.MessageId.ToString());

        var properties = CreateProperties(message, Activity.Current);
        await PublishAsync(message.Destination, properties, message.Body, cancellationToken).ConfigureAwait(false);
    }

    internal static BasicProperties CreateProperties(TransportMessage message, Activity? activity)
    {
        var headers = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in message.Headers)
            headers[key] = Encoding.UTF8.GetBytes(value);
        headers[MessageHeaders.SentAt] = Encoding.UTF8.GetBytes(message.SentAt.ToString("O"));
        if (activity is not null)
        {
            headers[MessageHeaders.TraceParent] = Encoding.ASCII.GetBytes(activity.Id!);
            if (!string.IsNullOrEmpty(activity.TraceStateString))
                headers[MessageHeaders.TraceState] = Encoding.ASCII.GetBytes(activity.TraceStateString);
        }

        return new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            Type = message.MessageType,
            MessageId = message.MessageId.ToString(),
            CorrelationId = message.CorrelationId,
            Timestamp = new AmqpTimestamp(new DateTimeOffset(DateTime.SpecifyKind(message.SentAt, DateTimeKind.Utc)).ToUnixTimeSeconds()),
            Headers = headers
        };
    }

    internal async Task PublishAsync(string queue, BasicProperties properties, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        // A channel must not be used by two threads at once.
        await _publishLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_channel is not { IsOpen: true })
            {
                var connection = await _connection.GetAsync(cancellationToken).ConfigureAwait(false);
                _channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
                    cancellationToken).ConfigureAwait(false);
                _declared.Clear();
            }

            if (!_declared.ContainsKey(queue))
            {
                await DeclareQueueAsync(_channel, queue, cancellationToken).ConfigureAwait(false);
                _declared[queue] = true;
            }

            await _channel.BasicPublishAsync(string.Empty, queue, false, properties, body, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _publishLock.Release();
        }
    }

    /// <summary>Reads the envelope back from the properties of a delivered message.</summary>
    internal static MessageContext ReadEnvelope(string queue, IReadOnlyBasicProperties properties)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (properties.Headers is not null)
            foreach (var (key, value) in properties.Headers)
                if (value switch { byte[] bytes => Encoding.UTF8.GetString(bytes), null => null, _ => value.ToString() } is { } text)
                    headers[key] = text;
        if (properties.Type is { } type)
            headers.TryAdd(MessageHeaders.MessageType, type);
        return MessageContext.From(queue, headers, properties.MessageId, properties.CorrelationId);
    }

    internal static Task DeclareQueueAsync(IChannel channel, string queue, CancellationToken cancellationToken) =>
        channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, arguments: null,
            cancellationToken: cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
            await _channel.DisposeAsync().ConfigureAwait(false);
        _publishLock.Dispose();
    }
}
