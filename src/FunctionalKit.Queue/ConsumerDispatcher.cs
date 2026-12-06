using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Queue;

/// <summary>
/// Runs every <see cref="IMessageConsumer{TMessage}"/> of a message in a fresh scope, retrying failures
/// as set in <see cref="QueueOptions"/>. Transports call this; application code does not need to.
/// </summary>
public sealed class ConsumerDispatcher
{
    private static readonly ConcurrentDictionary<Type, Invoker> Invokers = new();

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly QueueOptions _options;
    private readonly ILogger<ConsumerDispatcher> _logger;

    public ConsumerDispatcher(IServiceScopeFactory scopeFactory, QueueOptions options, ILogger<ConsumerDispatcher> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Delivers the message. Returns false when a consumer still failed after every retry.
    /// </summary>
    public async Task<bool> DispatchAsync(object message, CancellationToken cancellationToken)
    {
        var messageType = message.GetType();
        var invoker = Invokers.GetOrAdd(messageType,
            static type => (Invoker)Activator.CreateInstance(typeof(Invoker<>).MakeGenericType(type))!);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                await invoker.InvokeAsync(scope.ServiceProvider, message, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < _options.MaxRetries)
            {
                _logger.LogWarning(ex, "Consumer for {MessageType} failed (attempt {Attempt} of {Total}), retrying",
                    messageType.Name, attempt + 1, _options.MaxRetries + 1);
                await Task.Delay(_options.RetryDelay * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Consumer for {MessageType} failed after {Total} attempts; message dropped",
                    messageType.Name, attempt + 1);
                return false;
            }
        }
    }

    private abstract class Invoker
    {
        public abstract Task InvokeAsync(IServiceProvider services, object message, CancellationToken cancellationToken);
    }

    private sealed class Invoker<TMessage> : Invoker where TMessage : class
    {
        public override async Task InvokeAsync(IServiceProvider services, object message, CancellationToken cancellationToken)
        {
            foreach (var consumer in services.GetServices<IMessageConsumer<TMessage>>())
                await consumer.ConsumeAsync((TMessage)message, cancellationToken).ConfigureAwait(false);
        }
    }
}
