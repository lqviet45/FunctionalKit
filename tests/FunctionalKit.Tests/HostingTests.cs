using FunctionalKit.Core.Messaging;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.Queue;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Tests;

public record OrderPlaced(int OrderId);

public class OrderInbox
{
    public TaskCompletionSource<int> Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public class OrderPlacedConsumer(OrderInbox inbox) : IMessageConsumer<OrderPlaced>
{
    public Task ConsumeAsync(OrderPlaced message, CancellationToken cancellationToken)
    {
        inbox.Received.TrySetResult(message.OrderId);
        return Task.CompletedTask;
    }
}

public class HostingTests
{
    [Fact]
    public async Task Zero_config_host_runs_messaging_and_the_in_memory_queue()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Services.AddLogging();
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddSingleton<OrderInbox>();
        builder.AddFunctionalKit();

        using var host = builder.Build();
        await host.StartAsync();

        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("memory", setup.Cache);
        Assert.Equal("in-memory", setup.Queue);

        using (var scope = host.Services.CreateScope())
        {
            var messenger = scope.ServiceProvider.GetRequiredService<IMessenger>();
            Assert.Equal("pong z", await messenger.QueryAsync(new Ping("z")));
        }

        await host.Services.GetRequiredService<IMessageBus>().PublishAsync(new OrderPlaced(42));
        var received = await host.Services.GetRequiredService<OrderInbox>().Received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(42, received);

        await host.StopAsync();
    }

    [Fact]
    public void Connection_strings_switch_on_redis_and_rabbitmq()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Redis"] = "localhost:6379",
            ["ConnectionStrings:RabbitMQ"] = "amqp://guest:guest@localhost:5672"
        });
        builder.AddFunctionalKit();

        using var host = builder.Build();

        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("memory + redis", setup.Cache);
        Assert.Equal("rabbitmq", setup.Queue);
        Assert.IsType<FunctionalKit.Queue.RabbitMQ.RabbitMqTransport>(host.Services.GetRequiredService<IMessageTransport>());
        Assert.Contains("Redis", host.Services.GetRequiredService<IDistributedCache>().GetType().Name);
    }

    [Fact]
    public void FunctionalKit_section_overrides_defaults()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FunctionalKit:EnableQueue"] = "false",
            ["FunctionalKit:Behaviors:EnableRetry"] = "true",
            ["FunctionalKit:Behaviors:MaxRetries"] = "7"
        });
        builder.AddFunctionalKit();

        using var host = builder.Build();

        Assert.Equal("off", host.Services.GetRequiredService<FunctionalKitSetup>().Queue);
        Assert.Equal(7, host.Services.GetRequiredService<FunctionalKit.Configuration.BehaviorOptions>().MaxRetries);
        Assert.Null(host.Services.GetService<IMessageBus>());
    }
}
