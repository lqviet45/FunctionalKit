# FunctionalKit.Queue and Queue.RabbitMQ

```bash
dotnet add package FunctionalKit.Queue
dotnet add package FunctionalKit.Queue.RabbitMQ   # optional transport
```

Background work through a message queue, in two types: publish with `IMessageBus`, handle with `IMessageConsumer<T>`. The same code runs on an in-process queue or on RabbitMQ.

## Publishing and consuming

```csharp
public record OrderPlaced(int OrderId);

public class SendReceipt(IEmailSender email) : IMessageConsumer<OrderPlaced>
{
    public Task ConsumeAsync(OrderPlaced message, CancellationToken ct) =>
        email.SendReceiptAsync(message.OrderId, ct);
}

// anywhere:
await bus.PublishAsync(new OrderPlaced(42));
```

Consumers are found by assembly scanning and each message is handled in its own dependency injection scope. A consumer that throws is retried (`FunctionalKit:Queue:MaxRetries`, default 3) with a growing delay.

## Queue names

Each message type gets its own queue, named after the type. To choose the name:

```csharp
[QueueName("orders.placed")]
public record OrderPlaced(int OrderId);
```

## In-process

The default. Messages are processed in the background of the same app, `MaxConcurrency` at a time. Messages still waiting are lost when the app stops and are not shared between instances, which is fine for development and for best-effort work.

## RabbitMQ

With `FunctionalKit.Hosting`, set `ConnectionStrings:RabbitMQ` (or `Queue`, `MessageBroker`) and the queue moves to RabbitMQ. Queues are durable, messages persistent, and each consumer holds at most `PrefetchCount` unacknowledged messages. A health check is registered.

On its own:

```csharp
builder.Services.AddFunctionalKitQueue(typeof(Program).Assembly);
builder.Services.AddFunctionalKitRabbitMq("amqp://guest:guest@localhost:5672");
```

## Tracing

Each delivered message runs in an `Activity` from the `FunctionalKit.Queue` source (`consume OrderPlaced`). With RabbitMQ, the client library's own publish and receive spans are traced too.
