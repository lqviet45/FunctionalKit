using System.Collections.Concurrent;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.Queue;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Outbox.Tests;

public class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
}

public class Shipment
{
    public int Id { get; set; }
    public int OrderId { get; set; }
}

public class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<Shipment> Shipments => Set<Shipment>();
}

public class OtherDbContext(DbContextOptions<OtherDbContext> options) : DbContext(options);

public record OrderPlaced(int OrderId);

/// <summary>Messages received by the test consumers, with their envelopes.</summary>
public class Received
{
    public ConcurrentQueue<(string Consumer, object Message, Guid? MessageId, string? CorrelationId)> All { get; } = new();

    public TaskCompletionSource First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Add(string consumer, object message, IMessageContext context)
    {
        All.Enqueue((consumer, message, context.MessageId, context.CorrelationId));
        First.TrySetResult();
    }

    public int Count(string consumer) => All.Count(x => x.Consumer == consumer);
}

/// <summary>Writes a shipment for each order, so the inbox and the consumer's changes are saved together.</summary>
public class ShipOrder(ShopDbContext db, Received received, IMessageContext context) : IMessageConsumer<OrderPlaced>
{
    public Task ConsumeAsync(OrderPlaced message, CancellationToken cancellationToken)
    {
        db.Shipments.Add(new Shipment { OrderId = message.OrderId });
        received.Add(nameof(ShipOrder), message, context);
        return Task.CompletedTask;
    }
}

/// <summary>Fails the first time it sees each order, then succeeds.</summary>
public class FlakyEmail(Received received, IMessageContext context, FlakyState state) : IMessageConsumer<OrderPlaced>
{
    public Task ConsumeAsync(OrderPlaced message, CancellationToken cancellationToken)
    {
        if (state.Fail && state.Seen.TryAdd(message.OrderId, true))
            throw new InvalidOperationException("SMTP down");
        received.Add(nameof(FlakyEmail), message, context);
        return Task.CompletedTask;
    }
}

public class FlakyState
{
    public bool Fail { get; set; }
    public ConcurrentDictionary<int, bool> Seen { get; } = new();
}

/// <summary>A transport that fails while <see cref="Broken"/> is true, and records what it sent.</summary>
public class FakeTransport : IMessageTransport
{
    public bool Broken { get; set; }
    public ConcurrentQueue<TransportMessage> Sent { get; } = new();
    public string Name => "fake";

    public Task SendAsync(TransportMessage message, CancellationToken cancellationToken = default)
    {
        if (Broken)
            throw new InvalidOperationException("broker unreachable");
        Sent.Enqueue(message);
        return Task.CompletedTask;
    }
}

/// <summary>A SQLite database in a temporary file, deleted at the end.</summary>
public sealed class SqliteFile : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"fk-outbox-{Guid.NewGuid():N}.db");

    public string ConnectionString => $"Data Source={Path};Pooling=False";

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(Path))
            File.Delete(Path);
    }
}

internal static class TestHost
{
    public static IHost Create(string connectionString, Action<IServiceCollection>? services = null,
        Action<FunctionalKitHostingOptions>? configure = null, IDictionary<string, string?>? settings = null,
        bool postgres = false)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            ApplicationName = "fk-outbox-tests"
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = connectionString,
            ["FunctionalKit:Outbox:PollingInterval"] = "00:00:00.200",
            ["FunctionalKit:Outbox:RetryDelay"] = "00:00:00.100",
            ["FunctionalKit:Queue:RetryDelay"] = "00:00:00.010"
        });
        if (settings is not null)
            builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.Services.AddSingleton<Received>();
        builder.Services.AddSingleton<FlakyState>();
        services?.Invoke(builder.Services);
        builder.AddFunctionalKit(configure, typeof(TestHost).Assembly);
        builder.AddFunctionalKitDbContext<ShopDbContext>((o, cs) =>
        {
            if (postgres) o.UseNpgsql(cs);
            else o.UseSqlite(cs);
        });
        return builder.Build();
    }

    public static async Task CreateDatabaseAsync(this IHost host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ShopDbContext>().Database.EnsureCreatedAsync();
    }

    public static async Task<T> WithDbAsync<T>(this IHost host, Func<ShopDbContext, Task<T>> action)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ShopDbContext>());
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition not met in time.");
            await Task.Delay(50);
        }
    }
}
