using FunctionalKit.Extensions;
using FunctionalKitApi.Todos;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Messaging, pipeline behaviors, cache, queue, health checks and OpenTelemetry, all from conventions:
// - ConnectionStrings:Redis    -> Redis as the shared second-level cache (memory only without it)
// - ConnectionStrings:RabbitMQ -> RabbitMQ for IMessageBus (in-process queue without it)
// - OTEL_EXPORTER_OTLP_ENDPOINT -> traces, metrics and logs exported over OTLP
// A typo or a malformed value stops startup with a message that says how to fix it.
// Fine-tune anything in the "FunctionalKit" section of appsettings.json.
//#if (aspire)
// Run FunctionalKitApi.AppHost (F5) and it supplies all of these, plus ConnectionStrings:Default for Postgres.
//#endif
builder.AddFunctionalKit();
builder.Services.AddFunctionalKitAspNetCore();

// Postgres through EF Core. The connection string is ConnectionStrings:Default; a health check comes with it.
builder.AddFunctionalKitDbContext<AppDbContext>((options, connectionString) => options.UseNpgsql(connectionString));

var app = builder.Build();
app.UseFunctionalKit(); // ProblemDetails, plus /health, /health/ready and /health/live

if (app.Environment.IsDevelopment())
{
    // Creates the tables on first run. Switch to EF Core migrations before going to production.
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
}

app.MapGet("/", () => Results.Redirect("/todos"));
app.MapTodos();

app.Run();
