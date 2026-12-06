using System.Collections.Concurrent;
using FunctionalKit.Core.Messaging.PipelineBehaviors;
using FunctionalKit.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Core.Messaging;

/// <summary>
/// Default <see cref="IMessenger"/>. Resolves the handler for the request's runtime type and runs every
/// pipeline behavior registered for that concrete request type, in registration order.
/// </summary>
/// <remarks>
/// Behaviors are resolved as <c>IQueryPipelineBehavior&lt;TConcreteQuery, TResponse&gt;</c>, so behaviors with
/// extra constraints (for example <c>where TQuery : IValidatable</c>) run only for requests that satisfy them.
/// Handler exceptions are not wrapped: they reach the caller as they were thrown.
/// </remarks>
public class Messenger : IMessenger
{
    private static readonly ConcurrentDictionary<(Type Request, Type Response), object> Wrappers = new();

    private readonly IServiceProvider _serviceProvider;

    public Messenger(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    }

    public Task<TResponse> QueryAsync<TResponse>(IQuery<TResponse> query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var wrapper = (RequestWrapper<TResponse>)Wrappers.GetOrAdd((query.GetType(), typeof(TResponse)),
            static key => Activator.CreateInstance(typeof(QueryWrapper<,>).MakeGenericType(key.Request, key.Response))!);
        return wrapper.HandleAsync(query, _serviceProvider, cancellationToken);
    }

    public Task SendAsync(ICommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var wrapper = (RequestWrapper<Unit>)Wrappers.GetOrAdd((command.GetType(), typeof(void)),
            static key => Activator.CreateInstance(typeof(CommandWrapper<>).MakeGenericType(key.Request))!);
        return wrapper.HandleAsync(command, _serviceProvider, cancellationToken);
    }

    public Task<TResponse> SendAsync<TResponse>(ICommand<TResponse> command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var wrapper = (RequestWrapper<TResponse>)Wrappers.GetOrAdd((command.GetType(), typeof(TResponse)),
            static key => Activator.CreateInstance(typeof(CommandWrapper<,>).MakeGenericType(key.Request, key.Response))!);
        return wrapper.HandleAsync(command, _serviceProvider, cancellationToken);
    }

    public Task PublishAsync<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : INotification
    {
        ArgumentNullException.ThrowIfNull(notification);
        var wrapper = (NotificationWrapper)Wrappers.GetOrAdd((notification.GetType(), typeof(INotification)),
            static key => Activator.CreateInstance(typeof(NotificationWrapper<>).MakeGenericType(key.Request))!);
        return wrapper.HandleAsync(notification, _serviceProvider, cancellationToken);
    }

    private abstract class RequestWrapper<TResponse>
    {
        public abstract Task<TResponse> HandleAsync(object request, IServiceProvider services, CancellationToken cancellationToken);
    }

    private sealed class QueryWrapper<TQuery, TResponse> : RequestWrapper<TResponse>
        where TQuery : IQuery<TResponse>
    {
        public override Task<TResponse> HandleAsync(object request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var query = (TQuery)request;
            var handler = services.GetService<IQueryHandler<TQuery, TResponse>>()
                          ?? throw new HandlerNotFoundException(typeof(TQuery), typeof(IQueryHandler<TQuery, TResponse>));

            Func<Task<TResponse>> pipeline = () => handler.HandleAsync(query, cancellationToken);
            foreach (var behavior in services.GetServices<IQueryPipelineBehavior<TQuery, TResponse>>().Reverse())
            {
                var next = pipeline;
                pipeline = () => behavior.HandleAsync(query, next, cancellationToken);
            }

            return MessagingDiagnostics.Trace("query", typeof(TQuery), pipeline);
        }
    }

    private sealed class CommandWrapper<TCommand> : RequestWrapper<Unit>
        where TCommand : ICommand
    {
        public override async Task<Unit> HandleAsync(object request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var command = (TCommand)request;
            var handler = services.GetService<ICommandHandler<TCommand>>()
                          ?? throw new HandlerNotFoundException(typeof(TCommand), typeof(ICommandHandler<TCommand>));

            Func<Task> pipeline = () => handler.HandleAsync(command, cancellationToken);
            foreach (var behavior in services.GetServices<ICommandPipelineBehavior<TCommand>>().Reverse())
            {
                var next = pipeline;
                pipeline = () => behavior.HandleAsync(command, next, cancellationToken);
            }

            return await MessagingDiagnostics.Trace("command", typeof(TCommand), async () =>
            {
                await pipeline().ConfigureAwait(false);
                return Unit.Value;
            }).ConfigureAwait(false);
        }
    }

    private sealed class CommandWrapper<TCommand, TResponse> : RequestWrapper<TResponse>
        where TCommand : ICommand<TResponse>
    {
        public override Task<TResponse> HandleAsync(object request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var command = (TCommand)request;
            var handler = services.GetService<ICommandHandler<TCommand, TResponse>>()
                          ?? throw new HandlerNotFoundException(typeof(TCommand), typeof(ICommandHandler<TCommand, TResponse>));

            Func<Task<TResponse>> pipeline = () => handler.HandleAsync(command, cancellationToken);
            foreach (var behavior in services.GetServices<ICommandPipelineBehavior<TCommand, TResponse>>().Reverse())
            {
                var next = pipeline;
                pipeline = () => behavior.HandleAsync(command, next, cancellationToken);
            }

            return MessagingDiagnostics.Trace("command", typeof(TCommand), pipeline);
        }
    }

    private abstract class NotificationWrapper
    {
        public abstract Task HandleAsync(object notification, IServiceProvider services, CancellationToken cancellationToken);
    }

    private sealed class NotificationWrapper<TNotification> : NotificationWrapper
        where TNotification : INotification
    {
        public override async Task HandleAsync(object notification, IServiceProvider services, CancellationToken cancellationToken)
        {
            var typed = (TNotification)notification;
            var handlers = services.GetServices<INotificationHandler<TNotification>>().ToList();
            if (handlers.Count == 0)
                return;

            await MessagingDiagnostics.Trace("notification", typeof(TNotification), async () =>
            {
                await RunHandlersAsync(typed, handlers, cancellationToken).ConfigureAwait(false);
                return Unit.Value;
            }).ConfigureAwait(false);
        }

        private static async Task RunHandlersAsync(TNotification typed, List<INotificationHandler<TNotification>> handlers,
            CancellationToken cancellationToken)
        {
            var tasks = handlers.Select(async handler =>
            {
                try
                {
                    await handler.HandleAsync(typed, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new PipelineBehaviorException(handler.GetType(), typeof(TNotification), "Notification handler failed", ex);
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
    }
}
