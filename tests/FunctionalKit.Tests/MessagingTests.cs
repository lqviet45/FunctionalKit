using FunctionalKit.Behaviors;
using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;
using FunctionalKit.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Tests;

public record Ping(string Name) : IQuery<string>;

public class PingHandler : IQueryHandler<Ping, string>
{
    public Task<string> HandleAsync(Ping query, CancellationToken cancellationToken = default) =>
        Task.FromResult($"pong {query.Name}");
}

public record ValidatedPing(string Name) : IQuery<string>, IValidatable
{
    public Validation<Unit> Validate() =>
        string.IsNullOrWhiteSpace(Name) ? Validation<Unit>.Failure("Name is required") : Validation<Unit>.Success(Unit.Value);
}

public class ValidatedPingHandler : IQueryHandler<ValidatedPing, string>
{
    public Task<string> HandleAsync(ValidatedPing query, CancellationToken cancellationToken = default) =>
        Task.FromResult(query.Name);
}

public class CallCounter
{
    public int Count;
}

public record CachedQuery(int Id) : IQuery<Result<int>>, ICacheable
{
    public string CacheKey => $"cached:{Id}";
    public TimeSpan CacheDuration => TimeSpan.FromMinutes(1);
}

public class CachedQueryHandler(CallCounter counter) : IQueryHandler<CachedQuery, Result<int>>
{
    public Task<Result<int>> HandleAsync(CachedQuery query, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref counter.Count);
        return Task.FromResult(Result<int>.Success(query.Id * 10));
    }
}

public record CreateThing(string Name) : ICommand<int>;

public class CreateThingHandler : ICommandHandler<CreateThing, int>
{
    public Task<int> HandleAsync(CreateThing command, CancellationToken cancellationToken = default) =>
        Task.FromResult(command.Name.Length);
}

public record Explode : ICommand;

public class ExplodeHandler : ICommandHandler<Explode>
{
    public Task HandleAsync(Explode command, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("boom");
}

public record ThingHappened(string Name) : INotification;

public class ThingHappenedHandler(CallCounter counter) : INotificationHandler<ThingHappened>
{
    public Task HandleAsync(ThingHappened notification, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref counter.Count);
        return Task.CompletedTask;
    }
}

public class MessagingTests
{
    private static ServiceProvider Build(Action<FunctionalKit.Configuration.BehaviorOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<CallCounter>();
        services.AddFunctionalKit(configure ?? (_ => { }), typeof(MessagingTests).Assembly);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Fact]
    public async Task Query_reaches_its_handler()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();
        var messenger = scope.ServiceProvider.GetRequiredService<IMessenger>();

        Assert.Equal("pong a", await messenger.QueryAsync(new Ping("a")));
    }

    [Fact]
    public async Task Validation_behavior_runs_for_validatable_queries()
    {
        using var provider = Build(o => o.EnableValidation = true);
        using var scope = provider.CreateScope();
        var messenger = scope.ServiceProvider.GetRequiredService<IMessenger>();

        var ex = await Assert.ThrowsAsync<ValidationException>(() => messenger.QueryAsync(new ValidatedPing("")));
        Assert.Equal(["Name is required"], ex.Errors);
        Assert.Equal("ok", await messenger.QueryAsync(new ValidatedPing("ok")));
    }

    [Fact]
    public async Task Caching_behavior_calls_the_handler_once()
    {
        using var provider = Build(o => o.EnableCaching = true);
        var counter = provider.GetRequiredService<CallCounter>();

        for (var i = 0; i < 3; i++)
        {
            using var scope = provider.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IMessenger>().QueryAsync(new CachedQuery(4));
            Assert.Equal(40, result.Value);
        }

        Assert.Equal(1, counter.Count);
    }

    [Fact]
    public void Every_builtin_behavior_can_be_enabled_together()
    {
        using var provider = Build(o =>
        {
            o.EnableLogging = o.EnableValidation = o.EnableCaching = true;
            o.EnablePerformanceMonitoring = o.EnableRetry = o.EnableCircuitBreaker = true;
        });
        using var scope = provider.CreateScope();

        var behaviors = scope.ServiceProvider.GetServices<IQueryPipelineBehavior<Ping, string>>().ToList();
        Assert.Contains(behaviors, b => b is QueryLoggingBehavior<Ping, string>);
        Assert.Contains(behaviors, b => b is QueryRetryBehavior<Ping, string>);
        Assert.Contains(behaviors, b => b is QueryPerformanceBehavior<Ping, string>);
        Assert.Contains(behaviors, b => b is QueryCircuitBreakerBehavior<Ping, string>);
    }

    [Fact]
    public void Registering_twice_does_not_duplicate_behaviors_or_handlers()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<CallCounter>();
        services.AddFunctionalKit(o => o.EnableLogging = true, typeof(MessagingTests).Assembly);
        services.AddFunctionalKit(o => o.EnableLogging = true, typeof(MessagingTests).Assembly);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.Single(scope.ServiceProvider.GetServices<IQueryPipelineBehavior<Ping, string>>(),
            b => b is QueryLoggingBehavior<Ping, string>);
        Assert.Single(scope.ServiceProvider.GetServices<IQueryHandler<Ping, string>>());
    }

    [Fact]
    public async Task Command_with_response_and_notifications_work()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();
        var messenger = scope.ServiceProvider.GetRequiredService<IMessenger>();

        Assert.Equal(5, await messenger.SendAsync(new CreateThing("hello")));

        INotification notification = new ThingHappened("x");
        await messenger.PublishAsync(notification);
        Assert.Equal(1, provider.GetRequiredService<CallCounter>().Count);
    }

    [Fact]
    public async Task Handler_exceptions_are_not_wrapped()
    {
        using var provider = Build();
        using var scope = provider.CreateScope();
        var messenger = scope.ServiceProvider.GetRequiredService<IMessenger>();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => messenger.SendAsync(new Explode()));
        Assert.Equal("boom", ex.Message);
    }
}
