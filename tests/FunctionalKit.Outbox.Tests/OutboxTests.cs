using FunctionalKit.Exceptions;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Outbox.Tests;

public class OutboxTests
{
    [Fact]
    public async Task Installing_the_package_puts_the_outbox_tables_in_the_model_and_makes_the_bus_transactional()
    {
        using var db = new SqliteFile();
        using var host = TestHost.Create(db.ConnectionString);

        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Contains("outbox", setup.Modules.Keys);
        Assert.Contains("outbox", setup.HealthChecks);

        await using var scope = host.Services.CreateAsyncScope();
        Assert.IsType<OutboxMessageBus>(scope.ServiceProvider.GetRequiredService<IMessageBus>());
        var model = scope.ServiceProvider.GetRequiredService<ShopDbContext>().Model;
        Assert.Equal(OutboxMessage.TableName, model.FindEntityType(typeof(OutboxMessage))!.GetTableName());
        Assert.Equal(InboxMessage.TableName, model.FindEntityType(typeof(InboxMessage))!.GetTableName());
    }

    [Fact]
    public async Task A_published_message_is_saved_with_the_data_then_delivered_with_its_id()
    {
        using var db = new SqliteFile();
        using var host = TestHost.Create(db.ConnectionString);
        await host.CreateDatabaseAsync();
        await host.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var shop = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            shop.Orders.Add(new Order { Id = 7, Customer = "An" });
            await bus.PublishAsync(new OrderPlaced(7));
            await shop.SaveChangesAsync();
        }

        var received = host.Services.GetRequiredService<Received>();
        await TestHost.WaitUntilAsync(() => Task.FromResult(received.Count(nameof(ShipOrder)) == 1 && received.Count(nameof(FlakyEmail)) == 1));

        var row = await host.WithDbAsync(shop => shop.Set<OutboxMessage>().SingleAsync());
        var delivered = received.All.First();
        Assert.Equal(row.Id, delivered.MessageId);
        Assert.Equal(new OrderPlaced(7), delivered.Message);
        await TestHost.WaitUntilAsync(() => host.WithDbAsync(async shop =>
            (await shop.Set<OutboxMessage>().SingleAsync()).SentAt is not null));

        // The consumer's change was saved together with its inbox record.
        Assert.Equal(1, await host.WithDbAsync(shop => shop.Shipments.CountAsync()));
        Assert.Equal(2, await host.WithDbAsync(shop => shop.Set<InboxMessage>().CountAsync(m => m.MessageId == row.Id)));
        await host.StopAsync();
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_transaction_rolls_back_or_SaveChanges_is_never_called()
    {
        using var db = new SqliteFile();
        var transport = new FakeTransport();
        using var host = TestHost.Create(db.ConnectionString, s => s.Replace(ServiceDescriptor.Singleton<IMessageTransport>(transport)));
        await host.CreateDatabaseAsync();
        await host.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var shop = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
            await using var transaction = await shop.Database.BeginTransactionAsync();
            shop.Orders.Add(new Order { Id = 1 });
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(new OrderPlaced(1));
            await shop.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        await using (var scope = host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(new OrderPlaced(2));

        await Task.Delay(700);
        Assert.Empty(transport.Sent);
        Assert.Equal(0, await host.WithDbAsync(shop => shop.Set<OutboxMessage>().CountAsync()));
        await host.StopAsync();
    }

    [Fact]
    public async Task A_broker_failure_is_retried_later_and_a_message_that_keeps_failing_is_kept()
    {
        using var db = new SqliteFile();
        var transport = new FakeTransport { Broken = true };
        using var host = TestHost.Create(db.ConnectionString, s => s.Replace(ServiceDescriptor.Singleton<IMessageTransport>(transport)),
            settings: new Dictionary<string, string?> { ["FunctionalKit:Outbox:MaxAttempts"] = "3" });
        await host.CreateDatabaseAsync();
        await host.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(new OrderPlaced(1));
            await scope.ServiceProvider.GetRequiredService<ShopDbContext>().SaveChangesAsync();
        }

        await TestHost.WaitUntilAsync(() => host.WithDbAsync(async shop =>
            (await shop.Set<OutboxMessage>().SingleAsync()).Attempts == 3));
        var failed = await host.WithDbAsync(shop => shop.Set<OutboxMessage>().SingleAsync());
        Assert.Null(failed.SentAt);
        Assert.Contains("broker unreachable", failed.LastError);
        Assert.Empty(transport.Sent);

        // Once given up on, the message is not picked up again, even after the broker is back...
        transport.Broken = false;
        await Task.Delay(500);
        Assert.Empty(transport.Sent);

        // ...until someone resets it.
        await host.WithDbAsync(shop => shop.Set<OutboxMessage>().ExecuteUpdateAsync(s => s.SetProperty(m => m.Attempts, 0)));
        await TestHost.WaitUntilAsync(() => Task.FromResult(transport.Sent.Count == 1));
        Assert.Equal(failed.Id, transport.Sent.Single().MessageId);
        await host.StopAsync();
    }

    [Fact]
    public async Task Two_DbContexts_need_a_choice_and_the_error_says_how()
    {
        using var db = new SqliteFile();
        using var ambiguous = TestHost.Create(db.ConnectionString,
            s => s.AddDbContext<OtherDbContext>(o => o.UseSqlite(db.ConnectionString)));
        var error = await Assert.ThrowsAsync<FunctionalKitConfigurationException>(() => ambiguous.StartAsync());
        Assert.True(error.Message.Contains("\"Outbox\": { \"DbContext\":"), error.Message);
        Assert.Contains("ShopDbContext", error.Message);

        using var chosen = TestHost.Create(db.ConnectionString,
            s => s.AddDbContext<OtherDbContext>(o => o.UseSqlite(db.ConnectionString)),
            settings: new Dictionary<string, string?> { ["FunctionalKit:Outbox:DbContext"] = "ShopDbContext" });
        await using var scope = chosen.Services.CreateAsyncScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ShopDbContext>().Model.FindEntityType(typeof(OutboxMessage)));
        Assert.Null(scope.ServiceProvider.GetRequiredService<OtherDbContext>().Model.FindEntityType(typeof(OutboxMessage)));
    }

    [Fact]
    public async Task The_outbox_can_be_turned_off_in_settings()
    {
        using var db = new SqliteFile();
        using var host = TestHost.Create(db.ConnectionString,
            settings: new Dictionary<string, string?> { ["FunctionalKit:Outbox:Enabled"] = "false" });
        await using var scope = host.Services.CreateAsyncScope();
        Assert.IsType<TransportMessageBus>(scope.ServiceProvider.GetRequiredService<IMessageBus>());
        Assert.Null(scope.ServiceProvider.GetRequiredService<ShopDbContext>().Model.FindEntityType(typeof(OutboxMessage)));
    }

    [Fact]
    public void Bad_settings_fail_at_startup_with_a_fix()
    {
        using var db = new SqliteFile();
        var error = Assert.Throws<FunctionalKitConfigurationException>(() => TestHost.Create(db.ConnectionString,
            settings: new Dictionary<string, string?> { ["FunctionalKit:Outbox:BatchSize"] = "0" }));
        Assert.Contains("FunctionalKit:Outbox:BatchSize", error.Message);
        Assert.Contains("FunctionalKit__Outbox__BatchSize", error.Message);
    }
}

public class InboxTests
{
    [Fact]
    public async Task The_same_message_delivered_twice_is_handled_once_per_consumer()
    {
        using var db = new SqliteFile();
        using var host = TestHost.Create(db.ConnectionString);
        await host.CreateDatabaseAsync();

        var dispatcher = host.Services.GetRequiredService<ConsumerDispatcher>();
        var envelope = new MessageContext { MessageId = Guid.CreateVersion7(), CorrelationId = "c-1", Destination = "OrderPlaced" };
        Assert.True((await dispatcher.DeliverAsync(new OrderPlaced(5), envelope, default)).Succeeded);
        Assert.True((await dispatcher.DeliverAsync(new OrderPlaced(5), envelope, default)).Succeeded);

        var received = host.Services.GetRequiredService<Received>();
        Assert.Equal(1, received.Count(nameof(ShipOrder)));
        Assert.Equal(1, received.Count(nameof(FlakyEmail)));
        Assert.Equal("c-1", received.All.First().CorrelationId);
        Assert.Equal(1, await host.WithDbAsync(shop => shop.Shipments.CountAsync()));
    }

    [Fact]
    public async Task A_failing_consumer_is_retried_alone()
    {
        using var db = new SqliteFile();
        using var host = TestHost.Create(db.ConnectionString);
        await host.CreateDatabaseAsync();
        host.Services.GetRequiredService<FlakyState>().Fail = true;

        var dispatcher = host.Services.GetRequiredService<ConsumerDispatcher>();
        var result = await dispatcher.DeliverAsync(new OrderPlaced(9),
            new MessageContext { MessageId = Guid.CreateVersion7(), Destination = "OrderPlaced" }, default);

        Assert.True(result.Succeeded);
        var received = host.Services.GetRequiredService<Received>();
        Assert.Equal(1, received.Count(nameof(FlakyEmail)));
        // Without per-consumer retries, ShipOrder would have run (and written a shipment) twice.
        Assert.Equal(1, received.Count(nameof(ShipOrder)));
        Assert.Equal(1, await host.WithDbAsync(shop => shop.Shipments.CountAsync()));
    }

    [Fact]
    public async Task Messages_published_by_a_consumer_go_through_the_outbox_with_the_same_correlation_id()
    {
        using var db = new SqliteFile();
        var transport = new FakeTransport();
        using var host = TestHost.Create(db.ConnectionString, s =>
        {
            s.Replace(ServiceDescriptor.Singleton<IMessageTransport>(transport));
        });
        await host.CreateDatabaseAsync();
        await host.StartAsync();

        var dispatcher = host.Services.GetRequiredService<ConsumerDispatcher>();
        await dispatcher.DeliverAsync(new ForwardMe(3),
            new MessageContext { MessageId = Guid.CreateVersion7(), CorrelationId = "order-3", Destination = "ForwardMe" }, default);

        await TestHost.WaitUntilAsync(() => Task.FromResult(transport.Sent.Count == 1));
        var forwarded = transport.Sent.Single();
        Assert.Equal("Shipped", forwarded.Destination);
        Assert.Equal("order-3", forwarded.CorrelationId);
        await host.StopAsync();
    }
}

public record Shipped(int OrderId);

public record ForwardMe(int OrderId);

public class Forwarder(IMessageBus bus) : IMessageConsumer<ForwardMe>
{
    public Task ConsumeAsync(ForwardMe message, CancellationToken cancellationToken) =>
        bus.PublishAsync(new Shipped(message.OrderId), cancellationToken);
}
