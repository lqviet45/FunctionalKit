using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Outbox;

/// <summary>
/// Runs around every consumer when the outbox is on:
/// <list type="number">
/// <item>skips the message when <c>fk_inbox_messages</c> says this consumer already handled its id;</item>
/// <item>otherwise records it there, runs the consumer, and saves the DbContext, so the consumer's changes, the
/// inbox record and any message the consumer published are written in one transaction.</item>
/// </list>
/// A consumer marked <see cref="SkipInboxAttribute"/>, or a message without an id, is not recorded, but its
/// changes are still saved.
/// </summary>
internal sealed class InboxFilter(OutboxContextSelector selector, OutboxOptions options, ILogger<InboxFilter> logger)
    : IConsumeFilter
{
    public async Task InvokeAsync(ConsumeContext context, Func<Task> next)
    {
        if (!selector.IsActive)
        {
            await next().ConfigureAwait(false);
            return;
        }

        var db = selector.GetContext(context.Services);
        var cancellationToken = context.CancellationToken;
        Guid? messageId = options.Inbox && !Attribute.IsDefined(context.ConsumerType, typeof(SkipInboxAttribute))
            ? context.Envelope.MessageId
            : null;
        var consumer = OutboxMessage.Truncate(context.ConsumerType.FullName ?? context.ConsumerType.Name, 256);

        if (messageId is { } id)
        {
            if (await AlreadyHandledAsync(db, id, consumer, cancellationToken).ConfigureAwait(false))
            {
                Skip(context, id);
                return;
            }
            db.Set<InboxMessage>().Add(new InboxMessage { MessageId = id, Consumer = consumer, ReceivedAt = DateTime.UtcNow });
        }

        await next().ConfigureAwait(false);

        if (!db.ChangeTracker.HasChanges())
            return;
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException) when (messageId is not null)
        {
            // Another instance may have handled the same message at the same time and saved first.
            if (!await AlreadyHandledAsync(db, messageId.Value, consumer, cancellationToken).ConfigureAwait(false))
                throw;
            Skip(context, messageId.Value);
        }
    }

    private static Task<bool> AlreadyHandledAsync(DbContext db, Guid id, string consumer, CancellationToken cancellationToken) =>
        db.Set<InboxMessage>().AsNoTracking().AnyAsync(m => m.MessageId == id && m.Consumer == consumer, cancellationToken);

    private void Skip(ConsumeContext context, Guid id)
    {
        OutboxDispatcher.Duplicates.Add(1, new KeyValuePair<string, object?>("messaging.destination.name", context.Envelope.Destination));
        logger.LogInformation("{Consumer} already handled message {MessageId}; skipped", context.ConsumerType.Name, id);
    }
}
