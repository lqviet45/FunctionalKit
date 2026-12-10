using System.Collections.Concurrent;
using FunctionalKit.Hosting;
using FunctionalKit.Queue;
using FunctionalKit.Queue.RabbitMQ;
using Microsoft.Extensions.DependencyInjection;
using RabbitMQ.Client;

namespace FunctionalKit.IntegrationTests;

// Each test uses its own message type and queue so tests sharing the server cannot see each other's messages.

[QueueName("fk-it.invoice-issued")]
public record InvoiceIssued(Guid InvoiceId, decimal Amount);

[QueueName("fk-it.always-fails")]
public record AlwaysFails(Guid Id);

[QueueName("fk-it.bulk")]
public record BulkItem(int Number);

public class Inbox<T>
{
    public ConcurrentQueue<T> Messages { get; } = new();
    public TaskCompletionSource<T> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Add(T message)
    {
        Messages.Enqueue(message);
        First.TrySetResult(message);
    }

    /// <summary>Waits for one specific message, ignoring any other (for example one left on a shared queue).</summary>
    public async Task<T> WaitForAsync(Func<T, bool> match, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (Messages.FirstOrDefault(match) is { } found)
                return found;
            await Task.Delay(20);
        }

        throw new TimeoutException($"No matching {typeof(T).Name} within {timeout}; received: {string.Join(", ", Messages)}");
    }
}

public class InvoiceIssuedConsumer(Inbox<InvoiceIssued> inbox) : IMessageConsumer<InvoiceIssued>
{
    public Task ConsumeAsync(InvoiceIssued message, CancellationToken cancellationToken)
    {
        inbox.Add(message);
        return Task.CompletedTask;
    }
}

public class AlwaysFailsConsumer(Inbox<AlwaysFails> inbox) : IMessageConsumer<AlwaysFails>
{
    public Task ConsumeAsync(AlwaysFails message, CancellationToken cancellationToken)
    {
        inbox.Add(message);
        throw new InvalidOperationException("boom");
    }
}

public record SlowItem(Guid Id);

/// <summary>Still working when the host is asked to stop.</summary>
public class SlowItemConsumer(Inbox<SlowItem> inbox) : IMessageConsumer<SlowItem>
{
    public async Task ConsumeAsync(SlowItem message, CancellationToken cancellationToken)
    {
        inbox.Add(message);
        await Task.Delay(500, CancellationToken.None);
    }
}

public class BulkItemConsumer(Inbox<BulkItem> inbox) : IMessageConsumer<BulkItem>
{
    public Task ConsumeAsync(BulkItem message, CancellationToken cancellationToken)
    {
        inbox.Add(message);
        return Task.CompletedTask;
    }
}

[Collection(RabbitMqCollection.Name)]
public class RabbitMqTests(RabbitMqFixture rabbit)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private Dictionary<string, string?> Settings => new() { ["ConnectionStrings:RabbitMQ"] = rabbit.ConnectionString };

    private IServiceCollection Inboxes(IServiceCollection services) => services
        .AddSingleton<Inbox<InvoiceIssued>>()
        .AddSingleton<Inbox<AlwaysFails>>()
        .AddSingleton<Inbox<BulkItem>>()
        .AddSingleton<Inbox<SlowItem>>();

    [Fact]
    public async Task Connection_string_alone_switches_the_queue_to_rabbitmq_and_messages_round_trip()
    {
        using var host = TestHost.Create(Settings, s => Inboxes(s));
        await host.StartAsync();

        Assert.Equal("rabbitmq", host.Services.GetRequiredService<FunctionalKitSetup>().Queue);
        var bus = host.Services.GetRequiredService<IMessageBus>();
        Assert.IsType<RabbitMqTransport>(host.Services.GetRequiredService<IMessageTransport>());

        var sent = new InvoiceIssued(Guid.NewGuid(), 125.50m);
        await bus.PublishAsync(sent);

        var received = await host.Services.GetRequiredService<Inbox<InvoiceIssued>>().First.Task.WaitAsync(Timeout);
        Assert.Equal(sent, received);

        await host.StopAsync();
    }

    [Fact]
    public async Task Message_published_by_one_instance_is_consumed_by_another()
    {
        // The publisher is never started, so its consumers do not run: only the worker can receive.
        using var worker = TestHost.Create(Settings, s => Inboxes(s));
        using var publisher = TestHost.Create(Settings, s => Inboxes(s));
        await worker.StartAsync();

        var sent = new InvoiceIssued(Guid.NewGuid(), 9m);
        await publisher.Services.GetRequiredService<IMessageBus>().PublishAsync(sent);

        var workerInbox = worker.Services.GetRequiredService<Inbox<InvoiceIssued>>();
        var publisherInbox = publisher.Services.GetRequiredService<Inbox<InvoiceIssued>>();
        var received = await workerInbox.WaitForAsync(m => m == sent, Timeout);
        Assert.Equal(sent, received);
        Assert.DoesNotContain(sent, publisherInbox.Messages);

        await worker.StopAsync();
    }

    [Fact]
    public async Task Stopping_waits_for_messages_in_flight_so_they_are_not_delivered_again()
    {
        var sent = new SlowItem(Guid.NewGuid());
        using (var first = TestHost.Create(Settings, s => Inboxes(s)))
        {
            await first.StartAsync();
            await first.Services.GetRequiredService<IMessageBus>().PublishAsync(sent);
            await first.Services.GetRequiredService<Inbox<SlowItem>>().First.Task.WaitAsync(Timeout);
            await first.StopAsync(); // the consumer is still running: stopping must let it finish and acknowledge
        }

        using var second = TestHost.Create(Settings, s => Inboxes(s));
        await second.StartAsync();
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.DoesNotContain(sent, second.Services.GetRequiredService<Inbox<SlowItem>>().Messages);
        await second.StopAsync();
    }

    [Fact]
    public async Task Every_message_of_a_burst_is_delivered_once()
    {
        const int count = 200;
        using var host = TestHost.Create(Settings, s => Inboxes(s));
        await host.StartAsync();

        var bus = host.Services.GetRequiredService<IMessageBus>();
        await Task.WhenAll(Enumerable.Range(0, count).Select(i => bus.PublishAsync(new BulkItem(i))));

        var inbox = host.Services.GetRequiredService<Inbox<BulkItem>>();
        var deadline = DateTime.UtcNow + Timeout;
        while (inbox.Messages.Count < count && DateTime.UtcNow < deadline)
            await Task.Delay(50);

        Assert.Equal(Enumerable.Range(0, count), inbox.Messages.Select(m => m.Number).Order());

        await host.StopAsync();
    }

    [Fact]
    public async Task Failing_message_is_retried_then_removed_from_the_queue()
    {
        using var host = TestHost.Create(Settings, s => Inboxes(s), o =>
        {
            o.Queue.MaxRetries = 2;
            o.Queue.RetryDelay = TimeSpan.FromMilliseconds(10);
        });
        await host.StartAsync();

        var inbox = host.Services.GetRequiredService<Inbox<AlwaysFails>>();
        await host.Services.GetRequiredService<IMessageBus>().PublishAsync(new AlwaysFails(Guid.NewGuid()));

        // 1 attempt + 2 retries, then the message is rejected without requeue.
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline && (inbox.Messages.Count < 3 || await MessagesInQueueAsync("fk-it.always-fails") > 0))
            await Task.Delay(100);

        Assert.Equal(3, inbox.Messages.Count);
        Assert.Equal(0u, await MessagesInQueueAsync("fk-it.always-fails"));

        // Give a wrongly requeued message time to come back before checking it did not.
        await Task.Delay(500);
        Assert.Equal(3, inbox.Messages.Count);

        await host.StopAsync();
    }

    private async Task<uint> MessagesInQueueAsync(string queue)
    {
        var factory = new ConnectionFactory { Uri = new Uri(rabbit.ConnectionString) };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        var info = await channel.QueueDeclarePassiveAsync(queue);
        return info.MessageCount;
    }
}
