using System.Collections.Concurrent;
using System.Text.Json;
using RabbitMQ.Client;

namespace FunctionalKit.Queue.RabbitMQ;

/// <summary>
/// Publishes messages as JSON to a durable queue named by <see cref="QueueNames.For"/>.
/// </summary>
public sealed class RabbitMqMessageBus : IMessageBus, IAsyncDisposable
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RabbitMqConnection _connection;
    private readonly SemaphoreSlim _publishLock = new(1, 1);
    private readonly ConcurrentDictionary<string, bool> _declared = new();
    private IChannel? _channel;

    public RabbitMqMessageBus(RabbitMqConnection connection)
    {
        _connection = connection;
    }

    public async Task PublishAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        var messageType = message.GetType();
        var queue = QueueNames.For(messageType);
        var body = JsonSerializer.SerializeToUtf8Bytes(message, messageType, JsonOptions);
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            Type = messageType.FullName
        };

        // A channel must not be used by two threads at once.
        await _publishLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_channel is not { IsOpen: true })
            {
                var connection = await _connection.GetAsync(cancellationToken).ConfigureAwait(false);
                _channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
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
