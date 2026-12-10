using System.Text;
using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace FunctionalKit.Outbox.Tests;

/// <summary>
/// A PostgreSQL and a RabbitMQ server shared by the tests below. Images can be changed with
/// FK_TEST_POSTGRES_IMAGE and FK_TEST_RABBITMQ_IMAGE (for example to use mirror.gcr.io).
/// </summary>
public sealed class ServersFixture : IAsyncLifetime
{
    public PostgreSqlContainer Postgres { get; } = new PostgreSqlBuilder(
        Environment.GetEnvironmentVariable("FK_TEST_POSTGRES_IMAGE") ?? "postgres:17-alpine").Build();

    public RabbitMqContainer RabbitMq { get; } = new RabbitMqBuilder(
        Environment.GetEnvironmentVariable("FK_TEST_RABBITMQ_IMAGE") ?? "rabbitmq:4-alpine").Build();

    public Task InitializeAsync() => Task.WhenAll(Postgres.StartAsync(), RabbitMq.StartAsync());

    public async Task DisposeAsync()
    {
        await Postgres.DisposeAsync();
        await RabbitMq.DisposeAsync();
    }

    /// <summary>A fresh database on the shared server, so tests do not see each other's rows.</summary>
    public async Task<string> NewDatabaseAsync()
    {
        var name = "t" + Guid.NewGuid().ToString("N")[..12];
        await Postgres.ExecScriptAsync($"CREATE DATABASE {name};");
        return new Npgsql.NpgsqlConnectionStringBuilder(Postgres.GetConnectionString()) { Database = name }.ConnectionString;
    }
}

[CollectionDefinition(Name)]
public sealed class ServersCollection : ICollectionFixture<ServersFixture>
{
    public const string Name = "Postgres + RabbitMQ";
}

[Collection(ServersCollection.Name)]
public class ContainerTests(ServersFixture servers)
{
    private IHost Create(string database, Action<IServiceCollection>? services = null, bool rabbitMq = true) =>
        TestHost.Create(database, services, postgres: true, settings: rabbitMq
            ? new Dictionary<string, string?> { ["ConnectionStrings:RabbitMQ"] = servers.RabbitMq.GetConnectionString() }
            : null);

    [Fact]
    public async Task Order_and_event_commit_together_and_reach_the_consumer_through_RabbitMQ_once()
    {
        var database = await servers.NewDatabaseAsync();
        using var host = Create(database);
        await host.CreateDatabaseAsync();
        await host.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var shop = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            shop.Orders.Add(new Order { Id = 100, Customer = "Binh" });
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(new OrderPlaced(100));
            await shop.SaveChangesAsync();
        }

        var received = host.Services.GetRequiredService<Received>();
        await TestHost.WaitUntilAsync(() => Task.FromResult(received.Count(nameof(ShipOrder)) == 1), TimeSpan.FromSeconds(30));
        var row = await host.WithDbAsync(shop => shop.Set<OutboxMessage>().SingleAsync());
        Assert.Equal(row.Id, received.All.First(x => x.Consumer == nameof(ShipOrder)).MessageId);
        Assert.Equal(1, await host.WithDbAsync(shop => shop.Shipments.CountAsync(s => s.OrderId == 100)));
        await host.StopAsync();
    }

    [Fact]
    public async Task Two_instances_share_the_outbox_without_sending_a_message_twice()
    {
        var database = await servers.NewDatabaseAsync();
        var first = new FakeTransport();
        var second = new FakeTransport();
        using var a = Create(database, s => s.AddSingleton<IMessageTransport>(first), rabbitMq: false);
        using var b = Create(database, s => s.AddSingleton<IMessageTransport>(second), rabbitMq: false);
        await a.CreateDatabaseAsync();

        await using (var scope = a.Services.CreateAsyncScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            for (var i = 0; i < 300; i++)
                await bus.PublishAsync(new OrderPlaced(i));
            await scope.ServiceProvider.GetRequiredService<ShopDbContext>().SaveChangesAsync();
        }

        await Task.WhenAll(a.StartAsync(), b.StartAsync());
        await TestHost.WaitUntilAsync(() => Task.FromResult(first.Sent.Count + second.Sent.Count >= 300), TimeSpan.FromSeconds(30));
        await Task.Delay(500);

        var all = first.Sent.Concat(second.Sent).Select(m => m.MessageId).ToList();
        Assert.Equal(300, all.Count);
        Assert.Equal(300, all.Distinct().Count());
        Assert.Equal(0, await a.WithDbAsync(shop => shop.Set<OutboxMessage>().CountAsync(m => m.SentAt == null)));
        await Task.WhenAll(a.StopAsync(), b.StopAsync());
    }

    [Fact]
    public async Task A_message_that_keeps_failing_goes_to_the_RabbitMQ_dead_letter_queue_with_its_id_and_error()
    {
        var database = await servers.NewDatabaseAsync();
        using var host = Create(database);
        await host.CreateDatabaseAsync();
        await host.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(new Poison(1));
            await scope.ServiceProvider.GetRequiredService<ShopDbContext>().SaveChangesAsync();
        }
        var id = (await host.WithDbAsync(shop => shop.Set<OutboxMessage>().SingleAsync())).Id;

        var factory = new ConnectionFactory { Uri = new Uri(servers.RabbitMq.GetConnectionString()) };
        await using var connection = await factory.CreateConnectionAsync();
        BasicGetResult? dead = null;
        await TestHost.WaitUntilAsync(async () =>
        {
            // A failed BasicGet closes the channel, so each try gets a new one.
            await using var channel = await connection.CreateChannelAsync();
            try
            {
                dead = await channel.BasicGetAsync("Poison.dead-letter", autoAck: true);
            }
            catch (RabbitMQ.Client.Exceptions.OperationInterruptedException)
            {
                return false; // not declared yet
            }
            return dead is not null;
        }, TimeSpan.FromSeconds(30));

        Assert.Equal(id.ToString(), dead!.BasicProperties.MessageId);
        Assert.Equal("always broken", Encoding.UTF8.GetString((byte[])dead.BasicProperties.Headers![MessageHeaders.ExceptionMessage]!));
        await host.StopAsync();
    }
}

public record Poison(int Id);

public class PoisonConsumer : IMessageConsumer<Poison>
{
    public Task ConsumeAsync(Poison message, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("always broken");
}
