using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Outbox;

/// <summary>
/// Sends saved outbox messages through the <see cref="IMessageTransport"/>, and deletes old rows.
/// Several instances of the application can run it at once: each picks a batch by writing its own lock id
/// into the rows, so a message is not sent twice unless an instance stops halfway (at-least-once; the inbox on
/// the consuming side skips the duplicate). Messages are sent in the order they were created, but a message that
/// fails waits and is retried later, so order is not guaranteed.
/// </summary>
public sealed class OutboxDispatcher : BackgroundService
{
    /// <summary>Name of the <see cref="ActivitySource"/> and <see cref="Meter"/> of the outbox.</summary>
    public const string DiagnosticsName = "FunctionalKit.Outbox";

    internal static readonly ActivitySource Source = new(DiagnosticsName,
        typeof(OutboxDispatcher).Assembly.GetName().Version?.ToString());

    internal static readonly Meter Meter = new(DiagnosticsName, typeof(OutboxDispatcher).Assembly.GetName().Version?.ToString());
    internal static readonly Counter<long> Sent = Meter.CreateCounter<long>("functionalkit.outbox.sent", "{message}",
        "Messages the outbox handed to the broker");
    internal static readonly Counter<long> SendFailures = Meter.CreateCounter<long>("functionalkit.outbox.send_failures", "{message}",
        "Failed attempts to send an outbox message");
    internal static readonly Counter<long> Duplicates = Meter.CreateCounter<long>("functionalkit.inbox.duplicates", "{message}",
        "Messages a consumer skipped because it had already handled them");

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly OutboxContextSelector _selector;
    private readonly IMessageTransport _transport;
    private readonly OutboxSignal _signal;
    private readonly OutboxOptions _options;
    private readonly ILogger<OutboxDispatcher> _logger;

    public OutboxDispatcher(IServiceScopeFactory scopeFactory, OutboxContextSelector selector, IMessageTransport transport,
        OutboxSignal signal, OutboxOptions options, ILogger<OutboxDispatcher> logger)
    {
        _scopeFactory = scopeFactory;
        _selector = selector;
        _transport = transport;
        _signal = signal;
        _options = options;
        _logger = logger;
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _selector.ThrowIfInvalid();
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
            return;
        if (_selector.ContextType is not { } contextType)
        {
            _logger.LogWarning("FunctionalKit.Outbox is installed but no DbContext is registered, so messages are sent " +
                               "straight to the {Transport} transport. Register one with AddFunctionalKitDbContext<TContext>().",
                _transport.Name);
            return;
        }

        _logger.LogInformation("Outbox started: {Context} -> {Transport}, inbox {Inbox}", contextType.Name, _transport.Name,
            _options.Inbox ? "on" : "off");

        var nextCleanup = DateTime.UtcNow;
        var failing = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var sent = 0;
            try
            {
                sent = await DispatchAsync(stoppingToken).ConfigureAwait(false);
                if (DateTime.UtcNow >= nextCleanup)
                {
                    await CleanupAsync(stoppingToken).ConfigureAwait(false);
                    nextCleanup = DateTime.UtcNow + _options.CleanupInterval;
                }
                if (failing)
                    _logger.LogInformation("Outbox is reading {Table} again", OutboxMessage.TableName);
                failing = false;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                if (!failing)
                    _logger.LogError(ex, "Outbox could not read {Table} in {Context}. If the table does not exist yet, add it " +
                                         "with: dotnet ef migrations add AddFunctionalKitOutbox, then dotnet ef database update. " +
                                         "Retrying every {Interval}.",
                        OutboxMessage.TableName, contextType.Name, _options.PollingInterval);
                failing = true;
            }

            if (sent < _options.BatchSize)
            {
                try
                {
                    await _signal.WaitAsync(_options.PollingInterval, stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    /// <summary>Picks a batch of due messages and sends them. Returns how many were sent.</summary>
    internal async Task<int> DispatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = _selector.GetContext(scope.ServiceProvider);
        var messages = db.Set<OutboxMessage>();

        var now = DateTime.UtcNow;
        var lockId = Guid.NewGuid();
        var lockedUntil = now + _options.LockTimeout;
        var maxAttempts = _options.MaxAttempts;

        var due = await messages.AsNoTracking()
            .Where(m => m.SentAt == null && m.Attempts < maxAttempts && m.AvailableAt <= now &&
                        (m.LockedUntil == null || m.LockedUntil < now))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => m.Id)
            .Take(_options.BatchSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (due.Count == 0)
            return 0;

        // The WHERE is checked again by the UPDATE, so two instances never lock the same row.
        await messages
            .Where(m => due.Contains(m.Id) && m.SentAt == null && (m.LockedUntil == null || m.LockedUntil < now))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.LockedBy, lockId).SetProperty(m => m.LockedUntil, lockedUntil),
                cancellationToken).ConfigureAwait(false);

        var batch = await messages.AsNoTracking()
            .Where(m => m.LockedBy == lockId)
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var sent = 0;
        foreach (var message in batch)
        {
            if (await SendAsync(messages, message, cancellationToken).ConfigureAwait(false))
                sent++;
        }
        return sent;
    }

    private async Task<bool> SendAsync(DbSet<OutboxMessage> messages, OutboxMessage message, CancellationToken cancellationToken)
    {
        var transportMessage = message.ToTransportMessage();
        var parent = transportMessage.Headers.TryGetValue(MessageHeaders.TraceParent, out var traceParent) &&
                     ActivityContext.TryParse(traceParent, transportMessage.Headers.TryGetValue(MessageHeaders.TraceState, out var state) ? state : null,
                         isRemote: true, out var context)
            ? context
            : default;
        transportMessage.Headers.Remove(MessageHeaders.TraceParent);
        transportMessage.Headers.Remove(MessageHeaders.TraceState);

        using var activity = Source.StartActivity($"outbox send {message.Destination}", ActivityKind.Internal, parent);
        activity?.SetTag("messaging.destination.name", message.Destination);
        activity?.SetTag("messaging.message.id", message.Id.ToString());

        try
        {
            await _transport.SendAsync(transportMessage, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var attempts = message.Attempts + 1;
            var delay = TimeSpan.FromTicks(Math.Min(MaxRetryDelay.Ticks,
                _options.RetryDelay.Ticks * (long)Math.Pow(2, Math.Min(attempts - 1, 20))));
            var error = OutboxMessage.Truncate($"{ex.GetType().Name}: {ex.Message}", 2000);
            var availableAt = DateTime.UtcNow + delay;
            await messages.Where(m => m.Id == message.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(m => m.Attempts, attempts)
                    .SetProperty(m => m.AvailableAt, availableAt)
                    .SetProperty(m => m.LastError, error)
                    .SetProperty(m => m.LockedBy, (Guid?)null)
                    .SetProperty(m => m.LockedUntil, (DateTime?)null), CancellationToken.None).ConfigureAwait(false);

            SendFailures.Add(1, new KeyValuePair<string, object?>("messaging.destination.name", message.Destination));
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.AddException(ex);
            if (attempts >= _options.MaxAttempts)
                _logger.LogError(ex, "Outbox message {MessageId} to {Destination} failed {Attempts} times and will not be " +
                                     "retried. It stays in {Table} with SentAt = NULL; reset Attempts to 0 to send it again.",
                    message.Id, message.Destination, attempts, OutboxMessage.TableName);
            else
                _logger.LogWarning(ex, "Outbox could not send message {MessageId} to {Destination} (attempt {Attempts} of {Max}); " +
                                       "retrying in {Delay}", message.Id, message.Destination, attempts, _options.MaxAttempts, delay);
            return false;
        }

        var sentAt = DateTime.UtcNow;
        await messages.Where(m => m.Id == message.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.SentAt, sentAt)
                .SetProperty(m => m.LockedBy, (Guid?)null)
                .SetProperty(m => m.LockedUntil, (DateTime?)null), CancellationToken.None).ConfigureAwait(false);
        Sent.Add(1, new KeyValuePair<string, object?>("messaging.destination.name", message.Destination));
        return true;
    }

    /// <summary>Deletes sent messages and inbox records older than <see cref="OutboxOptions.Retention"/>.</summary>
    internal async Task CleanupAsync(CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = _selector.GetContext(scope.ServiceProvider);
        var cutoff = DateTime.UtcNow - _options.Retention;

        var outbox = await db.Set<OutboxMessage>().Where(m => m.SentAt != null && m.SentAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var inbox = await db.Set<InboxMessage>().Where(m => m.ReceivedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        if (outbox + inbox > 0)
            _logger.LogDebug("Outbox cleanup deleted {Outbox} sent message(s) and {Inbox} inbox record(s)", outbox, inbox);
    }
}
