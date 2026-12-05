using System.Diagnostics;
using FunctionalKit.Configuration;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Core.Messaging.PipelineBehaviors;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Behaviors;

/// <summary>
/// Logs a warning when a query takes longer than <see cref="BehaviorOptions.SlowQueryThresholdMs"/>.
/// </summary>
public class QueryPerformanceBehavior<TQuery, TResponse> : IQueryPipelineBehavior<TQuery, TResponse>
    where TQuery : IQuery<TResponse>
{
    private readonly ILogger<QueryPerformanceBehavior<TQuery, TResponse>> _logger;
    private readonly long _slowQueryThresholdMs;

    public QueryPerformanceBehavior(ILogger<QueryPerformanceBehavior<TQuery, TResponse>> logger, BehaviorOptions options)
    {
        _logger = logger;
        _slowQueryThresholdMs = options.SlowQueryThresholdMs;
    }

    public async Task<TResponse> HandleAsync(TQuery query, Func<Task<TResponse>> next, CancellationToken cancellationToken = default)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            var result = await next().ConfigureAwait(false);
            var elapsed = (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (elapsed > _slowQueryThresholdMs)
            {
                _logger.LogWarning("Slow query {QueryType} took {ElapsedMs}ms", typeof(TQuery).Name, elapsed);
            }

            return result;
        }
        catch (Exception)
        {
            _logger.LogError("Query {QueryType} failed after {ElapsedMs}ms",
                typeof(TQuery).Name, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            throw;
        }
    }
}
