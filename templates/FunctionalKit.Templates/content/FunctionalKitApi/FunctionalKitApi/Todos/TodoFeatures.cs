using FunctionalKit.Behaviors;
using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;
using FunctionalKit.Data.Abstraction;
using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;

namespace FunctionalKitApi.Todos;

// Handlers and consumers are found by assembly scanning: no registration needed.

/// <summary>Reads one todo. ICacheable: served from memory/Redis for a minute after the first read.</summary>
public record GetTodo(int Id) : IQuery<Result<TodoDto>>, ICacheable
{
    public string CacheKey => $"todo:{Id}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(1);
}

public class GetTodoHandler(IUnitOfWork<AppDbContext> db) : IQueryHandler<GetTodo, Result<TodoDto>>
{
    public async Task<Result<TodoDto>> HandleAsync(GetTodo query, CancellationToken cancellationToken = default)
    {
        var todo = await db.Repository<Todo, int>().GetByIdAsync(query.Id);
        return todo.HasValue
            ? Result<TodoDto>.Success(TodoDto.From(todo.Value))
            : Result<TodoDto>.Failure($"Todo {query.Id} was not found");
    }
}

public record ListTodos : IQuery<IReadOnlyList<TodoDto>>;

public class ListTodosHandler(IUnitOfWork<AppDbContext> db) : IQueryHandler<ListTodos, IReadOnlyList<TodoDto>>
{
    public async Task<IReadOnlyList<TodoDto>> HandleAsync(ListTodos query, CancellationToken cancellationToken = default) =>
        await db.Repository<Todo, int>().Query()
            .OrderBy(t => t.Id)
            .Select(t => new TodoDto(t.Id, t.Title, t.Done, t.CreatedAt))
            .ToListAsync(cancellationToken);
}

/// <summary>Creates a todo. IValidatable: invalid input never reaches the handler.</summary>
public record CreateTodo(string Title) : ICommand<Result<TodoDto>>, IValidatable
{
    public Validation<Unit> Validate() =>
        string.IsNullOrWhiteSpace(Title) ? Validation<Unit>.Failure("Title is required")
        : Title.Length > 200 ? Validation<Unit>.Failure("Title must be 200 characters or fewer")
        : Validation<Unit>.Success(Unit.Value);
}

public class CreateTodoHandler(IUnitOfWork<AppDbContext> db, IMessageBus bus) : ICommandHandler<CreateTodo, Result<TodoDto>>
{
    public async Task<Result<TodoDto>> HandleAsync(CreateTodo command, CancellationToken cancellationToken = default)
    {
        var todo = new Todo { Title = command.Title.Trim(), CreatedAt = DateTimeOffset.UtcNow };
        db.Repository<Todo, int>().Add(todo);
        await db.SaveChangesAsync(cancellationToken);

        // Goes through RabbitMQ when ConnectionStrings:RabbitMQ is set, otherwise an in-process queue.
        await bus.PublishAsync(new TodoCreated(todo.Id, todo.Title), cancellationToken);
        return Result<TodoDto>.Success(TodoDto.From(todo));
    }
}

/// <summary>Queue message. The queue is named after the type unless [QueueName] says otherwise.</summary>
public record TodoCreated(int Id, string Title);

public class TodoCreatedConsumer(ILogger<TodoCreatedConsumer> logger) : IMessageConsumer<TodoCreated>
{
    public Task ConsumeAsync(TodoCreated message, CancellationToken cancellationToken)
    {
        // Send an email, update a search index, call another service... Failures are retried.
        logger.LogInformation("Todo {Id} created: {Title}", message.Id, message.Title);
        return Task.CompletedTask;
    }
}
