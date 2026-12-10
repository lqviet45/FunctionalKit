using Testcontainers.Kafka;
using Testcontainers.MongoDb;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;

namespace FunctionalKit.IntegrationTests;

/// <summary>
/// One Redis server for every test in the <see cref="RedisCollection"/>, started once and removed at the end.
/// </summary>
public sealed class RedisFixture : IAsyncLifetime
{
    public RedisContainer Container { get; } = new RedisBuilder(Images.Redis).Build();

    /// <summary>StackExchange.Redis connection string, for example <c>127.0.0.1:32768</c>.</summary>
    public string ConnectionString => Container.GetConnectionString();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

/// <summary>
/// One RabbitMQ server for every test in the <see cref="RabbitMqCollection"/>.
/// </summary>
public sealed class RabbitMqFixture : IAsyncLifetime
{
    public RabbitMqContainer Container { get; } = new RabbitMqBuilder(Images.RabbitMq).Build();

    /// <summary>AMQP URI, for example <c>amqp://rabbitmq:rabbitmq@127.0.0.1:32769/</c>.</summary>
    public string ConnectionString => Container.GetConnectionString();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

/// <summary>
/// One MongoDB server for every test in the <see cref="MongoDbCollection"/>.
/// </summary>
public sealed class MongoDbFixture : IAsyncLifetime
{
    public MongoDbContainer Container { get; } = new MongoDbBuilder(Images.MongoDb).Build();

    /// <summary>MongoDB URL, for example <c>mongodb://mongo:mongo@127.0.0.1:32770/</c>.</summary>
    public string ConnectionString => Container.GetConnectionString();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

/// <summary>
/// One Kafka broker for every test in the <see cref="KafkaCollection"/>.
/// </summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    public KafkaContainer Container { get; } = new KafkaBuilder(Images.Kafka).Build();

    /// <summary>Bootstrap server, for example <c>127.0.0.1:32771</c>.</summary>
    public string ConnectionString => Container.GetBootstrapAddress();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}

[CollectionDefinition(Name)]
public sealed class MongoDbCollection : ICollectionFixture<MongoDbFixture>
{
    public const string Name = "MongoDB";
}

[CollectionDefinition(Name)]
public sealed class KafkaCollection : ICollectionFixture<KafkaFixture>
{
    public const string Name = "Kafka";
}

[CollectionDefinition(Name)]
public sealed class RedisCollection : ICollectionFixture<RedisFixture>
{
    public const string Name = "Redis";
}

[CollectionDefinition(Name)]
public sealed class RabbitMqCollection : ICollectionFixture<RabbitMqFixture>
{
    public const string Name = "RabbitMQ";
}

/// <summary>
/// Container images. Override with FK_TEST_REDIS_IMAGE, FK_TEST_RABBITMQ_IMAGE, FK_TEST_MONGODB_IMAGE or
/// FK_TEST_KAFKA_IMAGE, for example to use a registry mirror.
/// </summary>
internal static class Images
{
    public static string Redis => Environment.GetEnvironmentVariable("FK_TEST_REDIS_IMAGE") ?? "redis:7-alpine";

    public static string RabbitMq => Environment.GetEnvironmentVariable("FK_TEST_RABBITMQ_IMAGE") ?? "rabbitmq:4-alpine";

    public static string MongoDb => Environment.GetEnvironmentVariable("FK_TEST_MONGODB_IMAGE") ?? "mongo:8";

    public static string Kafka => Environment.GetEnvironmentVariable("FK_TEST_KAFKA_IMAGE") ?? "confluentinc/cp-kafka:7.9.0";
}
