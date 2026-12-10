# FunctionalKit.EntityFrameworkCore

```bash
dotnet add package FunctionalKit.EntityFrameworkCore
dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL   # or the provider you use
```

Repositories whose lookups return `Optional<T>`, a unit of work, and one-line registration that finds the connection string by convention. Namespaces: `FunctionalKit.Data`, `FunctionalKit.Data.Abstraction`, `FunctionalKit.Extensions`.

## Registration

```csharp
builder.AddFunctionalKitDbContext<AppDbContext>((options, cs) => options.UseNpgsql(cs));
```

This registers the `DbContext`, `IUnitOfWork<AppDbContext>`, `IRepositoryFactory` and a health check named after the context. The connection string is looked up as described in [Connection strings](../connection-strings.md#detected-names); if none is found, startup fails with the names it tried and an example.

Pass `connectionName` to try a specific name first:

```csharp
builder.AddFunctionalKitDbContext<ReportsDbContext>((o, cs) => o.UseSqlServer(cs), connectionName: "Reports");
```

## Using it

```csharp
public class GetTodoHandler(IUnitOfWork<AppDbContext> db) : IQueryHandler<GetTodo, Result<TodoDto>>
{
    public async Task<Result<TodoDto>> HandleAsync(GetTodo query, CancellationToken ct = default)
    {
        Optional<Todo> todo = await db.Repository<Todo, int>().GetByIdAsync(query.Id);
        return todo.Map(TodoDto.From).ToResult($"Todo {query.Id} was not found");
    }
}

// Writing
db.Repository<Todo, int>().Add(new Todo { Title = "Ship docs" });
await db.SaveChangesAsync(ct);
```

## The repository

| Method | Returns |
|---|---|
| `GetByIdAsync(id)`, `GetFirstAsync(predicate)` | `Optional<T>`, with optional includes |
| `GetAllAsync()`, `GetAllAsync(predicate)` | `IEnumerable<T>` |
| `ExistsAsync`, `CountAsync` | `bool`, `int` |
| `Query()`, `Query(predicate)` | `IQueryable<T>` for anything else |
| `Add`, `Update`, `Delete` (entity or id) and their `Range` versions | changes saved by `SaveChangesAsync` |
| `Query().GetPagedAsync(page, size)` (extension on `IQueryable<T>`) | items and total count |

For custom queries, derive from `RepositoryBase<T, TKey>` or use `Query()`.
