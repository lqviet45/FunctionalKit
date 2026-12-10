using System.Diagnostics;
using Confluent.Kafka;
using FunctionalKit.Hosting;
using FunctionalKit.Queue;
using FunctionalKit.Queue.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FunctionalKit.IntegrationTests;

[QueueName("fk-it.shipment-created")]
public record ShipmentCreated(Guid ShipmentId, string Carrier);

[QueueName("fk-it.kafka-always-fails")]
public record KafkaAlwaysFails(Guid Id);

public class ShipmentCreatedConsumer(Inbox<ShipmentCreated> inbox) : IMessageConsumer<ShipmentCreated>
{
    public Task ConsumeAsync(ShipmentCreated message, CancellationToken cancellationToken)
    {
        inbox.Add(message);
        return Task.CompletedTask;
    }
}

public class KafkaAlwaysFailsConsumer(Inbox<KafkaAlwaysFails> inbox) : IMessageConsumer<KafkaAlwaysFails>
{
    public Task ConsumeAsync(KafkaAlwaysFails message, CancellationToken cancellationToken)
    {
        inbox.Add(message);
        throw new InvalidOperationException("boom");
    }
}

[Collection(KafkaCollection.Name)]
public class KafkaTests(KafkaFixture kafka)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private Dictionary<string, string?> Settings(string group) => new()
    {
        ["ConnectionStrings:Kafka"] = kafka.ConnectionString,
        ["FunctionalKit:Kafka:GroupId"] = group,
        ["FunctionalKit:Queue:MaxRetries"] = "1",
        ["FunctionalKit:Queue:RetryDelay"] = "00:00:00.100"
    };

    private static IServiceCollection Inboxes(IServiceCollection services) => services
        .AddSingleton<Inbox<InvoiceIssued>>()
        .AddSingleton<Inbox<AlwaysFails>>()
        .AddSingleton<Inbox<BulkItem>>()
        .AddSingleton<Inbox<ShipmentCreated>>()
        .AddSingleton<Inbox<KafkaAlwaysFails>>();

    [Fact]
    public async Task Connection_string_alone_switches_the_queue_to_kafka_and_messages_round_trip_with_their_trace()
    {
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name.StartsWith("FunctionalKit.Queue", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a => { lock (spans) spans.Add(a); }
        };
        ActivitySource.AddActivityListener(listener);

        using var host = TestHost.Create(Settings("fk-it-roundtrip"), s => Inboxes(s));
        await host.StartAsync();

        Assert.Equal("kafka", host.Services.GetRequiredService<FunctionalKitSetup>().Queue);
        var bus = host.Services.GetRequiredService<IMessageBus>();
        Assert.IsType<KafkaTransport>(host.Services.GetRequiredService<IMessageTransport>());

        var sent = new ShipmentCreated(Guid.NewGuid(), "DHL");
        await bus.PublishAsync(sent);

        var received = await host.Services.GetRequiredService<Inbox<ShipmentCreated>>().First.Task.WaitAsync(Timeout);
        Assert.Equal(sent, received);

        await host.StopAsync();

        lock (spans)
        {
            var publish = spans.Single(s => s.DisplayName == "publish fk-it.shipment-created");
            Assert.Contains(spans, s => s.DisplayName == "receive fk-it.shipment-created" && s.TraceId == publish.TraceId);
        }
    }

    [Fact]
    public async Task Failing_message_goes_to_the_dead_letter_topic()
    {
        using var host = TestHost.Create(Settings("fk-it-dead-letter"), s => Inboxes(s));
        await host.StartAsync();

        var sent = new KafkaAlwaysFails(Guid.NewGuid());
        await host.Services.GetRequiredService<IMessageBus>().PublishAsync(sent);

        using var consumer = new ConsumerBuilder<Ignore, string>(new ConsumerConfig
        {
            BootstrapServers = kafka.ConnectionString,
            GroupId = "fk-it-dead-letter-reader-" + Guid.NewGuid(),
            AutoOffsetReset = AutoOffsetReset.Earliest
        }).Build();
        consumer.Subscribe("fk-it.kafka-always-fails.dead-letter");

        var deadline = DateTime.UtcNow + Timeout;
        string? found = null;
        while (found is null && DateTime.UtcNow < deadline)
        {
            ConsumeResult<Ignore, string>? result;
            try
            {
                result = consumer.Consume(TimeSpan.FromSeconds(1));
            }
            catch (ConsumeException)
            {
                continue; // the dead-letter topic is created on the first failure
            }
            if (result?.Message.Value.Contains(sent.Id.ToString()) == true)
                found = result.Message.Value;
        }

        Assert.NotNull(found);
        Assert.True(host.Services.GetRequiredService<Inbox<KafkaAlwaysFails>>().Messages.Count >= 2, "retried once before giving up");
        await host.StopAsync();
    }

    [Fact]
    public async Task Kafka_health_check_is_healthy_against_a_real_broker()
    {
        using var host = TestHost.Create(new Dictionary<string, string?> { ["ConnectionStrings:Kafka"] = kafka.ConnectionString },
            s => Inboxes(s));

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.Equal(HealthStatus.Healthy, report.Entries["kafka"].Status);
    }
}
