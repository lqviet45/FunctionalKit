using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Queue;

/// <summary>
/// Delivers a message to every <see cref="IMessageConsumer{TMessage}"/> of its type. Each consumer runs in a fresh
/// scope, through the registered <see cref="IConsumeFilter"/>s, and is retried on its own as set in
/// <see cref="QueueOptions"/>: when one consumer fails, the others are not run again.
/// Transports call this; application code does not need to.
/// </summary>
public sealed class ConsumerDispatcher
{
    private static readonly ConcurrentDictionary<Type, Invoker> Invokers = new();

    /// <summary>Name of the <see cref="ActivitySource"/> that traces each delivered message.</summary>
    public const string ActivitySourceName = "FunctionalKit.Queue";

    private static readonly ActivitySource Source = new(ActivitySourceName,
        typeof(ConsumerDispatcher).Assembly.GetName().Version?.ToString());

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly QueueOptions _options;
    private readonly QueueRegistry? _registry;
    private readonly ILogger<ConsumerDispatcher> _logger;

    public ConsumerDispatcher(IServiceScopeFactory scopeFactory, QueueOptions options, ILogger<ConsumerDispatcher> logger,
        QueueRegistry? registry = null)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
        _registry = registry;
    }

    /// <summary>
    /// Delivers the message. Returns false when a consumer still failed after every retry.
    /// </summary>
    public async Task<bool> DispatchAsync(object message, CancellationToken cancellationToken) =>
        (await DeliverAsync(message, null, cancellationToken).ConfigureAwait(false)).Succeeded;

    /// <summary>
    /// Delivers the message with its envelope (id, correlation id, headers), which consumers can read through
    /// <see cref="IMessageContext"/>.
    /// </summary>
    public async Task<DispatchResult> DeliverAsync(object message, MessageContext? envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var messageType = message.GetType();
        envelope ??= new MessageContext { Destination = QueueNames.For(messageType) };
        var invoker = Invokers.GetOrAdd(messageType,
            static type => (Invoker)Activator.CreateInstance(typeof(Invoker<>).MakeGenericType(type))!);

        var parent = Activity.Current is null ? ReadTraceContext(envelope.Headers) : default;
        using var activity = Source.StartActivity($"consume {messageType.Name}", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.destination.name", envelope.Destination);
        if (envelope.MessageId is { } id)
            activity?.SetTag("messaging.message.id", id.ToString());
        if (envelope.CorrelationId is { } correlation)
            activity?.SetTag("messaging.message.conversation_id", correlation);

        var consumerTypes = _registry?.ConsumersFor(messageType) is { Count: > 0 } known
            ? known
            : await DiscoverConsumersAsync(invoker).ConfigureAwait(false);

        var result = DispatchResult.Success;
        foreach (var consumerType in consumerTypes)
        {
            var outcome = await RunConsumerAsync(invoker, consumerType, message, envelope, cancellationToken).ConfigureAwait(false);
            if (!outcome.Succeeded && result.Succeeded)
                result = outcome;
        }

        if (!result.Succeeded)
        {
            activity?.SetStatus(ActivityStatusCode.Error, result.Exception?.Message);
            if (result.Exception is not null)
                activity?.AddException(result.Exception);
        }
        return result;
    }

    private async Task<DispatchResult> RunConsumerAsync(Invoker invoker, Type consumerType, object message,
        MessageContext envelope, CancellationToken cancellationToken)
    {
        var messageType = message.GetType();
        for (var attempt = 0; ; attempt++)
        {
            var context = envelope.CopyFor(attempt + 1);
            var previous = MessageContext.Current;
            MessageContext.Current = context;
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var filters = scope.ServiceProvider.GetServices<IConsumeFilter>().ToArray();
                var consumeContext = new ConsumeContext(scope.ServiceProvider, message, consumerType, context, cancellationToken);
                await RunAsync(0).ConfigureAwait(false);
                return DispatchResult.Success;

                Task RunAsync(int index) => index < filters.Length
                    ? filters[index].InvokeAsync(consumeContext, () => RunAsync(index + 1))
                    : invoker.InvokeAsync(scope.ServiceProvider, consumerType, message, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < _options.MaxRetries)
            {
                _logger.LogWarning(ex, "{Consumer} failed on {MessageType} (attempt {Attempt} of {Total}), retrying",
                    consumerType.Name, messageType.Name, attempt + 1, _options.MaxRetries + 1);
                await Task.Delay(_options.RetryDelay * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Consumer} failed on {MessageType} {MessageId} after {Total} attempts",
                    consumerType.Name, messageType.Name, envelope.MessageId, attempt + 1);
                return new DispatchResult(false, ex);
            }
            finally
            {
                MessageContext.Current = previous;
            }
        }
    }

    private async Task<IReadOnlyList<Type>> DiscoverConsumersAsync(Invoker invoker)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        return invoker.ConsumerTypes(scope.ServiceProvider);
    }

    private static ActivityContext ReadTraceContext(IReadOnlyDictionary<string, string> headers) =>
        headers.TryGetValue(MessageHeaders.TraceParent, out var parent) &&
        ActivityContext.TryParse(parent, headers.GetValueOrDefault(MessageHeaders.TraceState), isRemote: true, out var context)
            ? context
            : default;

    private abstract class Invoker
    {
        public abstract IReadOnlyList<Type> ConsumerTypes(IServiceProvider services);
        public abstract Task InvokeAsync(IServiceProvider services, Type consumerType, object message, CancellationToken cancellationToken);
    }

    private sealed class Invoker<TMessage> : Invoker where TMessage : class
    {
        public override IReadOnlyList<Type> ConsumerTypes(IServiceProvider services) =>
            services.GetServices<IMessageConsumer<TMessage>>().Select(c => c.GetType()).Distinct().ToList();

        public override Task InvokeAsync(IServiceProvider services, Type consumerType, object message, CancellationToken cancellationToken)
        {
            var consumer = services.GetServices<IMessageConsumer<TMessage>>().FirstOrDefault(c => c.GetType() == consumerType)
                           ?? throw new InvalidOperationException($"{consumerType.Name} is no longer registered as a consumer of {typeof(TMessage).Name}.");
            return consumer.ConsumeAsync((TMessage)message, cancellationToken);
        }
    }
}
