using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Queue;

/// <summary>
/// In-process queue, used when no other transport is configured. Messages live in memory and are
/// lost if the process stops, which is fine for development and for work that can be redone.
/// </summary>
public sealed class InMemoryMessageBus : IMessageBus
{
    private readonly Channel<object> _channel = Channel.CreateUnbounded<object>(new UnboundedChannelOptions
    {
        SingleReader = false,
        SingleWriter = false
    });

    internal ChannelReader<object> Reader => _channel.Reader;

    public Task PublishAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);
        return _channel.Writer.WriteAsync(message, cancellationToken).AsTask();
    }

    internal void Complete() => _channel.Writer.TryComplete();
}

/// <summary>
/// Background worker that drains <see cref="InMemoryMessageBus"/>. It stops at once when another
/// transport has replaced the in-memory bus.
/// </summary>
public sealed class InMemoryQueueWorker : BackgroundService
{
    private readonly IMessageBus _bus;
    private readonly ConsumerDispatcher _dispatcher;
    private readonly QueueOptions _options;
    private readonly ILogger<InMemoryQueueWorker> _logger;

    public InMemoryQueueWorker(IMessageBus bus, ConsumerDispatcher dispatcher, QueueOptions options, ILogger<InMemoryQueueWorker> logger)
    {
        _bus = bus;
        _dispatcher = dispatcher;
        _options = options;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_bus is not InMemoryMessageBus inMemory)
            return Task.CompletedTask;

        _logger.LogDebug("In-memory queue started with {Concurrency} worker(s)", _options.MaxConcurrency);
        var workers = Enumerable.Range(0, Math.Max(1, _options.MaxConcurrency))
            .Select(_ => RunAsync(inMemory, stoppingToken));
        return Task.WhenAll(workers);
    }

    private async Task RunAsync(InMemoryMessageBus bus, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in bus.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
                await _dispatcher.DispatchAsync(message, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
