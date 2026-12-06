using Microsoft.EntityFrameworkCore;

namespace FunctionalKitApi.Todos;

public class Todo
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public bool Done { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public record TodoDto(int Id, string Title, bool Done, DateTimeOffset CreatedAt)
{
    public static TodoDto From(Todo todo) => new(todo.Id, todo.Title, todo.Done, todo.CreatedAt);
}

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Todo> Todos => Set<Todo>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Todo>(todo =>
        {
            todo.Property(t => t.Title).HasMaxLength(200);
        });
    }
}
