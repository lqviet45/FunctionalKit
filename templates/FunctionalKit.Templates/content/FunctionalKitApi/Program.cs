using FunctionalKit.Extensions;
using FunctionalKitApi.Todos;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Messaging, pipeline behaviors, cache and queue, all from conventions:
// - ConnectionStrings:Redis    -> Redis as the shared second-level cache (memory only without it)
// - ConnectionStrings:RabbitMQ -> RabbitMQ for IMessageBus (in-process queue without it)
// Fine-tune anything in the "FunctionalKit" section of appsettings.json.
builder.AddFunctionalKit();
builder.Services.AddFunctionalKitAspNetCore();

// Postgres through EF Core. The connection string is ConnectionStrings:Default.
builder.AddFunctionalKitDbContext<AppDbContext>((options, connectionString) => options.UseNpgsql(connectionString));

var app = builder.Build();
app.UseFunctionalKit();

if (app.Environment.IsDevelopment())
{
    // Creates the tables on first run. Switch to EF Core migrations before going to production.
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
}

app.MapGet("/", () => Results.Redirect("/todos"));
app.MapTodos();

app.Run();
