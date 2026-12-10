# FunctionalKit.Messaging

```bash
dotnet add package FunctionalKit.Messaging
```

An in-process mediator for queries, commands and notifications, with a pipeline of behaviors around each handler. Namespaces: `FunctionalKit.Core.Messaging`, `FunctionalKit.Behaviors`.

## Requests and handlers

| Request | Handler | Sent with |
|---|---|---|
| `IQuery<TResponse>` | `IQueryHandler<TQuery, TResponse>` | `messenger.QueryAsync(query)` |
| `ICommand` | `ICommandHandler<TCommand>` | `messenger.SendAsync(command)` |
| `ICommand<TResponse>` | `ICommandHandler<TCommand, TResponse>` | `messenger.SendAsync(command)` |
| `INotification` | any number of `INotificationHandler<T>` | `messenger.PublishAsync(notification)` |

```csharp
public record GetUser(int Id) : IQuery<Result<UserDto>>;

public class GetUserHandler(IUnitOfWork<AppDbContext> db) : IQueryHandler<GetUser, Result<UserDto>>
{
    public async Task<Result<UserDto>> HandleAsync(GetUser query, CancellationToken ct = default) =>
        (await db.Repository<User, int>().GetByIdAsync(query.Id))
            .Map(UserDto.From)
            .ToResult($"User {query.Id} was not found");
}
```

## Built-in behaviors

| Behavior | Turned on by the request implementing | Default with `AddFunctionalKit()` |
|---|---|---|
| Logging | anything | on |
| Validation | `IValidatable` or `IAsyncValidatable` | on |
| Caching | `ICacheable` (queries) | on |
| Slow-query warning | anything (queries) | on, 500 ms |
| Retry | anything (queries) | off |
| Circuit breaker | anything (queries) | off |

A failed validation throws `ValidationException`; with `FunctionalKit.AspNetCore` it becomes a 400 ProblemDetails response. Failed results (`Result.IsFailure`) are never cached.

Custom behaviors implement `IQueryPipelineBehavior<TQuery, TResponse>` or `ICommandPipelineBehavior<...>` and are found by assembly scanning.

## Registration

With `FunctionalKit.Hosting`, `builder.AddFunctionalKit()` does it. Without it:

```csharp
builder.Services.AddFunctionalKit(options => options.EnableCaching = true, typeof(Program).Assembly);
```

## Tracing

Each query, command and notification runs in an `Activity` from the `FunctionalKit.Messaging` source.

## Learn more

- [CQRS and messaging guide](../../guides/cqrs.md)
- [Pipeline behaviors guide](../../guides/pipeline-behaviors.md)
