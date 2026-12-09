using System.Diagnostics;
using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Outbox;

/// <summary>
/// The <see cref="IMessageBus"/> used when the outbox is on. <see cref="PublishAsync{TMessage}"/> adds the message
/// to the DbContext of the current scope; it is written by the next <c>SaveChanges</c>, in the same transaction as
/// the rest of the changes, and sent by the dispatcher after that. Nothing is sent if <c>SaveChanges</c> is never
/// called. Without a DbContext the message is sent at once.
/// </summary>
public sealed class OutboxMessageBus : IMessageBus, IDisposable
{
    private readonly IServiceProvider _services;
    private readonly OutboxContextSelector _selector;
    private readonly IMessageTransport _transport;
    private readonly OutboxSignal _signal;
    private readonly ILogger<OutboxMessageBus> _logger;
    private DbContext? _context;
    private int _pending;

    public OutboxMessageBus(IServiceProvider services, OutboxContextSelector selector, IMessageTransport transport,
        OutboxSignal signal, ILogger<OutboxMessageBus> logger)
    {
        _services = services;
        _selector = selector;
        _transport = transport;
        _signal = signal;
        _logger = logger;
    }

    public Task PublishAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);
        var envelope = TransportMessage.Create(message);
        if (!_selector.IsActive)
            return _transport.SendAsync(envelope, cancellationToken);

        if (Activity.Current is { } activity)
        {
            envelope.Headers[MessageHeaders.TraceParent] = activity.Id!;
            if (!string.IsNullOrEmpty(activity.TraceStateString))
                envelope.Headers[MessageHeaders.TraceState] = activity.TraceStateString;
        }

        if (_context is null)
        {
            _context = _selector.GetContext(_services);
            _context.SavedChanges += OnSavedChanges;
        }

        _context.Set<OutboxMessage>().Add(OutboxMessage.From(envelope));
        Interlocked.Increment(ref _pending);
        return Task.CompletedTask;
    }

    private void OnSavedChanges(object? sender, SavedChangesEventArgs e)
    {
        if (Interlocked.Exchange(ref _pending, 0) > 0)
            _signal.Notify();
    }

    public void Dispose()
    {
        if (_context is not null)
            _context.SavedChanges -= OnSavedChanges;
        if (_pending > 0)
            _logger.LogWarning("{Count} message(s) published to the outbox were never saved, so they will not be sent. " +
                               "Call SaveChangesAsync() on {Context} after PublishAsync().", _pending, _context?.GetType().Name);
    }
}

/// <summary>
/// Wakes the dispatcher when messages were saved, so they leave without waiting for the next poll.
/// </summary>
public sealed class OutboxSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try
        {
            if (_signal.CurrentCount == 0)
                _signal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    internal Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _signal.WaitAsync(timeout, cancellationToken);
}
