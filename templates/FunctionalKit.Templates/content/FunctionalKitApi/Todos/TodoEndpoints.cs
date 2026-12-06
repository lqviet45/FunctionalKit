using FunctionalKit.AspNetCore;
using FunctionalKit.Core.Messaging;

namespace FunctionalKitApi.Todos;

public static class TodoEndpoints
{
    public static IEndpointRouteBuilder MapTodos(this IEndpointRouteBuilder app)
    {
        var todos = app.MapGroup("/todos");

        todos.MapGet("/", async (IMessenger messenger, CancellationToken ct) =>
            Results.Ok(await messenger.QueryAsync(new ListTodos(), ct)));

        todos.MapGet("/{id:int}", async (int id, IMessenger messenger, CancellationToken ct) =>
            (await messenger.QueryAsync(new GetTodo(id), ct)).ToHttpResult(StatusCodes.Status404NotFound));

        todos.MapPost("/", async (CreateTodo command, IMessenger messenger, CancellationToken ct) =>
            (await messenger.SendAsync(command, ct)).ToCreatedResult(todo => $"/todos/{todo.Id}"));

        return app;
    }
}
