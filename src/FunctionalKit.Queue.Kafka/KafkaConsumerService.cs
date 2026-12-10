using System.Diagnostics;
using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Queue.Kafka;

/// <summary>
/// Consumes one topic per message type that has an <see cref="IMessageConsumer{TMessage}"/>, in the consumer
/// group of the application. Offsets are committed after the consumers succeed, so a crash redelivers the
/// message (at-least-once). A message whose consumers still fail after every retry is copied to
/// <c>{topic}.dead-letter</c> and skipped.
/// </summary>
public sealed class KafkaConsumerService(
    KafkaConnection connection,
    KafkaOptions options,
    QueueRegistry registry,
    ConsumerDispatcher dispatcher,
    ILogger<KafkaConsumerService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (registry.MessageTypes.Count == 0)
            return Task.CompletedTask;

        // Consume() blocks its thread, so the loop gets one of its own.
        return Task.Factory.StartNew(() => RunAsync(stoppingToken), stoppingToken,
            TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var topics = registry.MessageTypes.ToDictionary(QueueNames.For);
        await connection.EnsureTopicsAsync(topics.Keys).ConfigureAwait(false);

        using var consumer = new ConsumerBuilder<Ignore, byte[]>(connection.Settings.Apply(new ConsumerConfig
        {
            GroupId = options.GroupId,
            ClientId = KafkaConnection.ClientId,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = true,
            EnableAutoOffsetStore = false
        }))
            .SetErrorHandler((_, error) => logger.LogWarning("Kafka consumer error: {Reason}", error.Reason))
            .Build();

        consumer.Subscribe(topics.Keys);
        logger.LogInformation("Consuming Kafka topics {Topics} in group {GroupId}", string.Join(", ", topics.Keys), options.GroupId);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                ConsumeResult<Ignore, byte[]> result;
                try
                {
                    result = consumer.Consume(stoppingToken);
                }
                catch (ConsumeException ex)
                {
                    logger.LogWarning(ex, "Could not read from Kafka: {Reason}", ex.Error.Reason);
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false);
                    continue;
                }

                if (result?.Message is null || !topics.TryGetValue(result.Topic, out var messageType))
                    continue;

                var handled = await HandleAsync(result, messageType, stoppingToken).ConfigureAwait(false);
                if (!handled && options.DeadLetterTopics)
                    await DeadLetterAsync(result, stoppingToken).ConfigureAwait(false);
                consumer.StoreOffset(result);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            consumer.Close();
        }
    }

    private async Task<bool> HandleAsync(ConsumeResult<Ignore, byte[]> result, Type messageType, CancellationToken stoppingToken)
    {
        using var activity = KafkaTransport.Source.StartActivity($"receive {result.Topic}", ActivityKind.Consumer,
            KafkaTransport.ReadTraceContext(result.Message.Headers));
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", result.Topic);
        activity?.SetTag("messaging.kafka.offset", result.Offset.Value);

        try
        {
            var message = MessageSerializer.Deserialize(result.Message.Value, messageType);
            return message is not null &&
                   (await dispatcher.DeliverAsync(message, KafkaTransport.ReadEnvelope(result.Topic, result.Message.Headers),
                       stoppingToken).ConfigureAwait(false)).Succeeded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not read message from Kafka topic {Topic} at offset {Offset}", result.Topic, result.Offset.Value);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            return false;
        }
    }

    private async Task DeadLetterAsync(ConsumeResult<Ignore, byte[]> result, CancellationToken stoppingToken)
    {
        var topic = result.Topic + ".dead-letter";
        try
        {
            await connection.EnsureTopicsAsync([topic]).ConfigureAwait(false);
            var headers = result.Message.Headers ?? [];
            headers.Add("original-offset", System.Text.Encoding.ASCII.GetBytes(result.TopicPartitionOffset.ToString()));
            await connection.Producer.ProduceAsync(topic, new Message<Null, byte[]> { Value = result.Message.Value, Headers = headers },
                stoppingToken).ConfigureAwait(false);
            logger.LogWarning("Message from {Topic} moved to {DeadLetterTopic}", result.Topic, topic);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Could not move message from {Topic} to {DeadLetterTopic}; it is skipped", result.Topic, topic);
        }
    }
}
