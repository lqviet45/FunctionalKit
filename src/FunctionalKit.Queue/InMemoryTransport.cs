using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Queue;

/// <summary>
/// In-process transport, used when no broker is configured. Messages live in memory and are lost if the process
/// stops, unless FunctionalKit.Outbox is installed: then they wait in the database until they are delivered.
/// </summary>
public sealed class InMemoryTransport : IMessageTransport
{
    private readonly Channel<TransportMessage> _channel = Channel.CreateUnbounded<TransportMessage>(new UnboundedChannelOptions
    {
        SingleReader = false,
        SingleWriter = false
    });

    public string Name => "in-memory";

    internal ChannelReader<TransportMessage> Reader => _channel.Reader;

    public Task SendAsync(TransportMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _channel.Writer.WriteAsync(message, cancellationToken).AsTask();
    }

    internal void Complete() => _channel.Writer.TryComplete();
}

/// <summary>
/// Background worker that drains <see cref="InMemoryTransport"/>. It stops at once when another transport has
/// replaced the in-memory one.
/// </summary>
public sealed class InMemoryQueueWorker : BackgroundService
{
    private readonly IMessageTransport _transport;
    private readonly ConsumerDispatcher _dispatcher;
    private readonly QueueRegistry _registry;
    private readonly QueueOptions _options;
    private readonly ILogger<InMemoryQueueWorker> _logger;

    public InMemoryQueueWorker(IMessageTransport transport, ConsumerDispatcher dispatcher, QueueRegistry registry,
        QueueOptions options, ILogger<InMemoryQueueWorker> logger)
    {
        _transport = transport;
        _dispatcher = dispatcher;
        _registry = registry;
        _options = options;
        _logger = logger;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_transport is not InMemoryTransport inMemory)
            return Task.CompletedTask;

        _logger.LogDebug("In-memory queue started with {Concurrency} worker(s)", _options.MaxConcurrency);
        var workers = Enumerable.Range(0, Math.Max(1, _options.MaxConcurrency))
            .Select(_ => RunAsync(inMemory, stoppingToken));
        return Task.WhenAll(workers);
    }

    private async Task RunAsync(InMemoryTransport transport, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var envelope in transport.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    var message = envelope.Instance ?? (_registry.MessageTypeFor(envelope.Destination) is { } type
                        ? MessageSerializer.Deserialize(envelope.Body.Span, type)
                        : null);
                    if (message is null)
                    {
                        _logger.LogDebug("No consumer for {Destination}; message {MessageId} skipped",
                            envelope.Destination, envelope.MessageId);
                        continue;
                    }

                    await _dispatcher.DeliverAsync(message, MessageContext.From(envelope), stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Could not deliver in-memory message {MessageId} to {Destination}",
                        envelope.MessageId, envelope.Destination);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
