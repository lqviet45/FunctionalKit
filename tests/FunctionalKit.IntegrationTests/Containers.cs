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
/// Container images. Override with FK_TEST_REDIS_IMAGE / FK_TEST_RABBITMQ_IMAGE, for example to use a registry mirror.
/// </summary>
internal static class Images
{
    public static string Redis => Environment.GetEnvironmentVariable("FK_TEST_REDIS_IMAGE") ?? "redis:7-alpine";

    public static string RabbitMq => Environment.GetEnvironmentVariable("FK_TEST_RABBITMQ_IMAGE") ?? "rabbitmq:4-alpine";
}
