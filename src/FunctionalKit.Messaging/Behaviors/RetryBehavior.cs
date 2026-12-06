using FunctionalKit.Configuration;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;

namespace FunctionalKit.Behaviors;

/// <summary>
/// Retries a failing query up to <see cref="BehaviorOptions.MaxRetries"/> times with a linear back-off.
/// Validation errors, open circuits and cancellation are never retried.
/// </summary>
public class QueryRetryBehavior<TQuery, TResponse> : IQueryPipelineBehavior<TQuery, TResponse>
    where TQuery : IQuery<TResponse>
{
    private readonly int _maxRetries;
    private readonly TimeSpan _delay;

    public QueryRetryBehavior(BehaviorOptions options)
    {
        _maxRetries = Math.Max(0, options.MaxRetries);
        _delay = options.RetryDelay;
    }

    public async Task<TResponse> HandleAsync(TQuery query, Func<Task<TResponse>> next, CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await next().ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < _maxRetries && IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_delay * (attempt + 1), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransient(Exception ex) =>
        ex is not (ValidationException or CircuitBreakerOpenException or OperationCanceledException);
}
