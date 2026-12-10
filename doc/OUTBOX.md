# Outbox and inbox

`FunctionalKit.Outbox` makes `IMessageBus` transactional: a message is only sent if the database changes made
alongside it were saved, and a consumer never handles the same message twice. It borrows the ideas of
MassTransit's Entity Framework outbox, without the rest of MassTransit.

## Why

Without an outbox, saving data and publishing an event are two separate steps:

- publish, then `SaveChanges` fails: consumers react to an order that does not exist;
- `SaveChanges`, then the broker is down or the app stops: the event is lost.

With the outbox, `PublishAsync` adds the message to your DbContext. `SaveChanges` writes it in the same transaction
as your data, and a background dispatcher sends it afterwards.

## Setup

```bash
dotnet add package FunctionalKit.Outbox
dotnet ef migrations add AddFunctionalKitOutbox
dotnet ef database update
```

`AddFunctionalKit()` finds the package. It uses:

- the **DbContext**: the only one registered, or the one named in `FunctionalKit:Outbox:DbContext`. With several
  contexts and no name, startup fails and says what to set. Without any DbContext, messages are sent directly and a
  warning is logged;
- the **transport** already configured: RabbitMQ, Kafka, or the in-process queue (which then survives restarts,
  since messages wait in the database).

Without `AddFunctionalKit()`: `builder.Services.AddFunctionalKitOutbox<AppDbContext>();`

The tables are added to the model by FunctionalKit, so you do not need to touch `OnModelCreating`. If your context's
options cannot be changed (for example a pool configured elsewhere), call `modelBuilder.AddFunctionalKitOutbox()`
in `OnModelCreating` yourself.

## Publishing

```csharp
public class PlaceOrderHandler(AppDbContext db, IMessageBus bus) : ICommandHandler<PlaceOrder, Result<int>>
{
    public async Task<Result<int>> HandleAsync(PlaceOrder command, CancellationToken ct)
    {
        var order = new Order(command.Customer);
        db.Orders.Add(order);
        await bus.PublishAsync(new OrderPlaced(order.Id), ct);
        await db.SaveChangesAsync(ct);   // required: without it, nothing is sent (a warning is logged)
        return order.Id;
    }
}
```

`IUnitOfWork<AppDbContext>.SaveChangesAsync()` works the same way, since it shares the scope's DbContext.
Inside an explicit transaction, the message is sent only after `CommitAsync`; a rollback discards it.

`IMessageBus` is **scoped** while the outbox is on. A singleton that needs to send at once can inject
`IMessageTransport` and call `SendAsync(TransportMessage.Create(message))`, which skips the outbox.

## Consuming

Each delivered message carries a `MessageId`, a `CorrelationId` and headers. Inject `IMessageContext` to read them.

For every consumer, FunctionalKit:

1. skips the message if `fk_inbox_messages` already has `(MessageId, consumer)`;
2. records it, runs the consumer, then calls `SaveChangesAsync()`. The consumer's changes, the inbox record and any
   message it published are written in one transaction.

Retries are per consumer: if one of two consumers fails, only that one runs again. When a consumer still fails after
`FunctionalKit:Queue:MaxRetries`, RabbitMQ copies the message to `{queue}.dead-letter` with `exception-type` and
`exception-message` headers (Kafka: `{topic}.dead-letter`). Turn that off with `FunctionalKit:Queue:DeadLetterQueues=false`.

Mark a consumer `[SkipInbox]` if it is idempotent on its own or does not use the database.

## Guarantees

- **At-least-once** delivery. If the app stops after sending but before marking a message sent, it is sent again;
  the inbox skips the duplicate.
- Several instances can run the dispatcher: each claims a batch by writing a lock id into the rows.
- Messages leave in the order they were saved, but a message that fails is retried later, so **order is not
  guaranteed**.
- After `MaxAttempts` failed sends a message stays in `fk_outbox_messages` with `SentAt = NULL`, the `outbox` health
  check reports Degraded, and an error is logged. Set `Attempts = 0` to send it again.

## Settings

All optional, under `FunctionalKit:Outbox` (or `builder.AddFunctionalKit(o => o.Outbox(x => ...))`):

| Setting | Default | |
|---|---|---|
| `Enabled` | `true` | Turn the outbox off while keeping the package |
| `DbContext` | only one registered | Context name, needed with several contexts |
| `Schema` | default schema | Schema of the two tables |
| `PollingInterval` | `00:00:01` | Poll interval; saved messages also wake the dispatcher at once |
| `BatchSize` | `100` | Messages per round |
| `MaxAttempts` | `10` | Send attempts before giving up |
| `RetryDelay` | `00:00:05` | First retry wait, doubled each time, at most 5 minutes |
| `LockTimeout` | `00:00:30` | How long an instance holds the batch it picked |
| `Retention` | `7.00:00:00` | Sent messages and inbox records older than this are deleted |
| `CleanupInterval` | `01:00:00` | How often old rows are deleted |
| `Inbox` | `true` | Skip messages a consumer already handled |
| `MaxPendingAge` | `00:05:00` | Health check is Degraded when a message waited longer |

## Tables

| `fk_outbox_messages` | |
|---|---|
| `Id` (PK, Guid v7) | message id, kept when sent |
| `MessageType`, `Destination`, `Body` (JSON), `Headers` (JSON), `CorrelationId` | the message |
| `CreatedAt`, `AvailableAt`, `Attempts`, `LastError` | scheduling and errors |
| `LockedBy`, `LockedUntil` | which dispatcher holds it |
| `SentAt` | null until the broker accepted it |

| `fk_inbox_messages` | |
|---|---|
| `MessageId`, `Consumer` (PK) | who handled what |
| `ReceivedAt` | for cleanup |

## Observability

- Health check `outbox` (tags `ready`, `outbox`, `database`).
- Traces from `FunctionalKit.Outbox`: the send span is a child of the request that published the message.
- Metrics: `functionalkit.outbox.sent`, `functionalkit.outbox.send_failures`, `functionalkit.inbox.duplicates`.

## Coming from MassTransit

| MassTransit | FunctionalKit |
|---|---|
| `AddEntityFrameworkOutbox<T>(o => o.UseBusOutbox())` | install the package |
| `modelBuilder.AddInboxStateEntity()` etc. | automatic |
| `IPublishEndpoint` (scoped) | `IMessageBus` (scoped with the outbox) |
| `ConsumeContext.MessageId` | `IMessageContext.MessageId` |
| `QueryDelay`, `DuplicateDetectionWindow` | `PollingInterval`, `Retention` |

Sagas, request/response, routing slips and several buses at once are out of scope.
