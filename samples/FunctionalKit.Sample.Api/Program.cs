using FunctionalKit.AspNetCore;
using FunctionalKit.Behaviors;
using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;
using FunctionalKit.Extensions;
using FunctionalKit.Queue;

var builder = WebApplication.CreateBuilder(args);

// Zero config: messaging, behaviors, cache, queue, health checks and OpenTelemetry. Add ConnectionStrings:Redis or
// ConnectionStrings:RabbitMQ to appsettings.json (or the environment) and they are used automatically, with
// health checks; set OTEL_EXPORTER_OTLP_ENDPOINT to export traces, metrics and logs.
builder.AddFunctionalKit();
builder.Services.AddFunctionalKitAspNetCore();

var app = builder.Build();
app.UseFunctionalKit(); // ProblemDetails, plus /health, /health/ready and /health/live

app.MapGet("/greet/{name}", async (string name, IMessenger messenger) =>
    (await messenger.QueryAsync(new Greet(name))).ToHttpResult());

app.MapPost("/orders/{id:int}", async (int id, IMessageBus bus) =>
{
    await bus.PublishAsync(new OrderPlaced(id));
    return Results.Accepted();
});

app.Run();

public record Greet(string Name) : IQuery<Result<string>>, IValidatable, ICacheable
{
    public string CacheKey => $"greet:{Name}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(5);

    public Validation<Unit> Validate() =>
        Name.Length > 50 ? Validation<Unit>.Failure("Name is too long") : Validation<Unit>.Success(Unit.Value);
}

public class GreetHandler : IQueryHandler<Greet, Result<string>>
{
    public Task<Result<string>> HandleAsync(Greet query, CancellationToken cancellationToken = default) =>
        Task.FromResult(query.Name == "nobody"
            ? Result<string>.Failure("Nobody to greet")
            : Result<string>.Success($"Hello, {query.Name}!"));
}

public record OrderPlaced(int OrderId);

public class OrderPlacedConsumer(ILogger<OrderPlacedConsumer> logger) : IMessageConsumer<OrderPlaced>
{
    public Task ConsumeAsync(OrderPlaced message, CancellationToken cancellationToken)
    {
        logger.LogInformation("Order {OrderId} received", message.OrderId);
        return Task.CompletedTask;
    }
}
