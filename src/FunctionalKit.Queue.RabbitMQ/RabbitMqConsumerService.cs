using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FunctionalKit.Queue.RabbitMQ;

/// <summary>
/// Consumes one queue per message type that has an <see cref="IMessageConsumer{TMessage}"/>.
/// A message is acknowledged after its consumers succeed; after the last retry fails it is rejected
/// without requeue, so a dead-letter exchange on the queue can keep it.
/// </summary>
public sealed class RabbitMqConsumerService : BackgroundService
{
    private readonly RabbitMqConnection _connection;
    private readonly QueueRegistry _registry;
    private readonly ConsumerDispatcher _dispatcher;
    private readonly QueueOptions _options;
    private readonly ILogger<RabbitMqConsumerService> _logger;
    private readonly List<IChannel> _channels = [];

    public RabbitMqConsumerService(RabbitMqConnection connection, QueueRegistry registry, ConsumerDispatcher dispatcher,
        QueueOptions options, ILogger<RabbitMqConsumerService> logger)
    {
        _connection = connection;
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

            await RabbitMqMessageBus.DeclareQueueAsync(channel, queue, stoppingToken).ConfigureAwait(false);
            await channel.BasicQosAsync(0, _options.PrefetchCount, false, stoppingToken).ConfigureAwait(false);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += async (_, delivery) =>
            {
                bool handled;
                try
                {
                    var message = JsonSerializer.Deserialize(delivery.Body.Span, messageType, RabbitMqMessageBus.JsonOptions);
                    handled = message is not null && await _dispatcher.DispatchAsync(message, stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Could not read message from queue {Queue}", queue);
                    handled = false;
                }

                if (handled)
                    await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken).ConfigureAwait(false);
                else
                    await channel.BasicNackAsync(delivery.DeliveryTag, false, false, stoppingToken).ConfigureAwait(false);
            };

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

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        foreach (var channel in _channels)
            await channel.DisposeAsync().ConfigureAwait(false);
        _channels.Clear();
    }
}
