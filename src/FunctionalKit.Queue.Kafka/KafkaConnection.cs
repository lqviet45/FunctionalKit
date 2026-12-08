using System.Collections.Concurrent;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Queue.Kafka;

/// <summary>
/// The application's shared Kafka producer and admin client, created on first use.
/// </summary>
public sealed class KafkaConnection : IDisposable
{
    private readonly KafkaConnectionSettings _settings;
    private readonly KafkaOptions _options;
    private readonly ILogger<KafkaConnection> _logger;
    private readonly Lazy<IProducer<Null, byte[]>> _producer;
    private readonly Lazy<IAdminClient> _admin;
    private readonly ConcurrentDictionary<string, Task> _topics = new();

    public KafkaConnection(KafkaConnectionSettings settings, KafkaOptions options, ILogger<KafkaConnection> logger)
    {
        _settings = settings;
        _options = options;
        _logger = logger;
        _producer = new(() => new ProducerBuilder<Null, byte[]>(settings.Apply(new ProducerConfig
        {
            ClientId = ClientId,
            Acks = Acks.All,
            EnableIdempotence = true
        })).Build());
        _admin = new(() => new AdminClientBuilder(settings.Apply(new AdminClientConfig { ClientId = ClientId })).Build());
    }

    internal static string ClientId => AppDomain.CurrentDomain.FriendlyName;

    public KafkaConnectionSettings Settings => _settings;

    public IProducer<Null, byte[]> Producer => _producer.Value;

    public IAdminClient Admin => _admin.Value;

    /// <summary>Creates the topics that do not exist yet, with the broker's default partitions and replicas.</summary>
    public Task EnsureTopicsAsync(IEnumerable<string> topics)
    {
        if (!_options.CreateTopics)
            return Task.CompletedTask;
        return Task.WhenAll(topics.Distinct().Select(topic => _topics.GetOrAdd(topic, CreateAsync)));
    }

    private async Task CreateAsync(string topic)
    {
        try
        {
            await Admin.CreateTopicsAsync(
                [new TopicSpecification { Name = topic, NumPartitions = -1, ReplicationFactor = -1 }]).ConfigureAwait(false);
            _logger.LogInformation("Created Kafka topic {Topic}", topic);
        }
        catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code is ErrorCode.TopicAlreadyExists or ErrorCode.NoError))
        {
        }
        catch (Exception ex)
        {
            _topics.TryRemove(topic, out _);
            _logger.LogWarning(ex, "Could not create Kafka topic {Topic}; it must exist or be auto-created by the broker", topic);
        }
    }

    public void Dispose()
    {
        if (_producer.IsValueCreated)
        {
            _producer.Value.Flush(TimeSpan.FromSeconds(5));
            _producer.Value.Dispose();
        }
        if (_admin.IsValueCreated)
            _admin.Value.Dispose();
    }
}
