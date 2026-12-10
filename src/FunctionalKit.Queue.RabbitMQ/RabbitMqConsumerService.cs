using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FunctionalKit.Queue.RabbitMQ;

/// <summary>
/// Consumes one queue per message type that has an <see cref="IMessageConsumer{TMessage}"/>.
/// A message is acknowledged after its consumers succeed. When a consumer still fails after the last retry, the
/// message is copied to <c>{queue}.dead-letter</c> with the error in its headers, then acknowledged
/// (turn this off with <see cref="QueueOptions.DeadLetterQueues"/>, and the message is dropped).
/// </summary>
public sealed class RabbitMqConsumerService : BackgroundService
{
    /// <summary>Suffix of the queue that keeps messages whose consumers failed.</summary>
    public const string DeadLetterSuffix = ".dead-letter";

    private readonly RabbitMqConnection _connection;
    private readonly RabbitMqTransport _transport;
    private readonly QueueRegistry _registry;
    private readonly ConsumerDispatcher _dispatcher;
    private readonly QueueOptions _options;
    private readonly ILogger<RabbitMqConsumerService> _logger;
    private readonly List<IChannel> _channels = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Task, byte> _inFlight = new();

    public RabbitMqConsumerService(RabbitMqConnection connection, RabbitMqTransport transport, QueueRegistry registry,
        ConsumerDispatcher dispatcher, QueueOptions options, ILogger<RabbitMqConsumerService> logger)
    {
        _connection = connection;
        _transport = transport;
        _registry = registry;
        _dispatcher = dispatcher;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_registry.MessageTypes.Count == 0)
            return;

        var connection = await _connection.GetAsync(stoppingToken).ConfigureAwait(false);

        foreach (var messageType in _registry.MessageTypes)
        {
            var queue = QueueNames.For(messageType);
            var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken).ConfigureAwait(false);
            _channels.Add(channel);

            await RabbitMqTransport.DeclareQueueAsync(channel, queue, stoppingToken).ConfigureAwait(false);
            await channel.BasicQosAsync(0, _options.PrefetchCount, false, stoppingToken).ConfigureAwait(false);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += async (_, delivery) =>
            {
                // Registered before any consumer code runs, so StopAsync always sees a message being handled.
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _inFlight.TryAdd(done.Task, 0);
                try
                {
                    await HandleAsync(delivery).ConfigureAwait(false);
                }
                finally
                {
                    _inFlight.TryRemove(done.Task, out byte _);
                    done.SetResult();
                }
            };

            async Task HandleAsync(BasicDeliverEventArgs delivery)
            {
                var envelope = RabbitMqTransport.ReadEnvelope(queue, delivery.BasicProperties);
                DispatchResult result;
                try
                {
                    var message = MessageSerializer.Deserialize(delivery.Body.Span, messageType);
                    result = message is null
                        ? new DispatchResult(false, new InvalidOperationException("The message body is empty."))
                        : await _dispatcher.DeliverAsync(message, envelope, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Could not read message {MessageId} from queue {Queue}", envelope.MessageId, queue);
                    result = new DispatchResult(false, ex);
                }

                if (!result.Succeeded && _options.DeadLetterQueues)
                    await DeadLetterAsync(queue, delivery, result.Exception, stoppingToken).ConfigureAwait(false);

                // Not stoppingToken: a message whose consumers finished must be acknowledged even while the host
                // stops, or the broker delivers it again.
                if (result.Succeeded || _options.DeadLetterQueues)
                    await channel.BasicAckAsync(delivery.DeliveryTag, false, CancellationToken.None).ConfigureAwait(false);
                else
                    await channel.BasicNackAsync(delivery.DeliveryTag, false, false, CancellationToken.None).ConfigureAwait(false);
            }

            await channel.BasicConsumeAsync(queue, autoAck: false, consumer, stoppingToken).ConfigureAwait(false);
            _logger.LogInformation("Consuming RabbitMQ queue {Queue} for {MessageType}", queue, messageType.Name);
        }

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task DeadLetterAsync(string queue, BasicDeliverEventArgs delivery, Exception? error, CancellationToken cancellationToken)
    {
        var target = queue + DeadLetterSuffix;
        try
        {
            var source = delivery.BasicProperties;
            var headers = source.Headers is null
                ? new Dictionary<string, object?>(StringComparer.Ordinal)
                : new Dictionary<string, object?>(source.Headers, StringComparer.Ordinal);
            if (error is not null)
            {
                headers[MessageHeaders.ExceptionType] = Encoding.UTF8.GetBytes(error.GetType().FullName ?? error.GetType().Name);
                headers[MessageHeaders.ExceptionMessage] = Encoding.UTF8.GetBytes(Truncate(error.Message, 2000));
            }

            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = source.ContentType,
                Type = source.Type,
                MessageId = source.MessageId,
                CorrelationId = source.CorrelationId,
                Timestamp = source.Timestamp,
                Headers = headers
            };
            await _transport.PublishAsync(target, properties, delivery.Body.ToArray(), cancellationToken).ConfigureAwait(false);
            _logger.LogWarning("Message {MessageId} from {Queue} moved to {DeadLetterQueue}", source.MessageId, queue, target);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not move message from {Queue} to {DeadLetterQueue}; it is dropped", queue, target);
        }
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);

        // Let messages being handled finish and be acknowledged before the channels close (bounded by the host's
        // shutdown timeout). Unfinished ones are not acknowledged, so the broker delivers them again.
        try
        {
            await Task.WhenAll(_inFlight.Keys).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            _logger.LogWarning("Stopped with {Count} RabbitMQ message(s) still being handled; they will be delivered again",
                _inFlight.Count);
        }

        foreach (var channel in _channels)
            await channel.DisposeAsync().ConfigureAwait(false);
        _channels.Clear();
    }
}
