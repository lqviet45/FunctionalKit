using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using FunctionalKit.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace FunctionalKit.Integrations;

/// <summary>Trace and metric names used by integrations.</summary>
public static class IntegrationTelemetry
{
    /// <summary>The ActivitySource and Meter name: <c>FunctionalKit.Integrations</c>.</summary>
    public const string Name = "FunctionalKit.Integrations";

    internal static readonly ActivitySource Source = new(Name);
    internal static readonly Meter Meter = new(Name);

    internal static readonly Counter<long> Calls = Meter.CreateCounter<long>(
        "functionalkit.integration.calls", description: "Calls to third-party integrations, by integration, operation and outcome.");

    internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>(
        "functionalkit.integration.duration", unit: "s", description: "Duration of integration calls, retries included.");
}

/// <summary>What one call shares with its retry and circuit breaker predicates.</summary>
internal sealed class CallState
{
    public bool AllowRetry { get; set; } = true;
    public IntegrationError? LastError { get; set; }
    public int Attempts { get; set; }
}

/// <summary>Per-integration settings, resilience pipeline and logger, shared by every instance of the integration.</summary>
internal sealed class IntegrationRuntime
{
    private static readonly ResiliencePropertyKey<CallState> StateKey = new("FunctionalKit.Integrations.CallState");
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

    private readonly ResiliencePipeline _pipeline;

    public IntegrationRuntime(string name, IntegrationOptions options, ILoggerFactory loggerFactory)
    {
        Name = name;
        Options = options;
        Logger = loggerFactory.CreateLogger($"FunctionalKit.Integrations.{name}");
        _pipeline = BuildPipeline(options);
    }

    public string Name { get; }
    public IntegrationOptions Options { get; }
    public ILogger Logger { get; }

    internal OAuth2TokenCache TokenCache { get; } = new();

    private ResiliencePipeline BuildPipeline(IntegrationOptions options)
    {
        var builder = new ResiliencePipelineBuilder();
        if (options.Retry.MaxRetries > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = options.Retry.MaxRetries,
                Delay = options.Retry.Delay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = args => ValueTask.FromResult(ShouldRetry(args.Context, args.Outcome.Exception)),
                DelayGenerator = args =>
                {
                    var retryAfter = State(args.Context)?.LastError?.RetryAfter;
                    return ValueTask.FromResult(retryAfter is { } wait && wait > TimeSpan.Zero
                        ? (TimeSpan?)(wait < MaxRetryAfter ? wait : MaxRetryAfter)
                        : null);
                },
                OnRetry = args =>
                {
                    var error = args.Outcome.Exception is TimeoutRejectedException
                        ? $"timed out after {Options.Timeout}"
                        : State(args.Context)?.LastError?.ToString();
                    Logger.LogInformation("Integration {Integration}: attempt {Attempt} failed ({Error}); retrying in {Delay} ms",
                        Name, args.AttemptNumber + 1, error, (int)args.RetryDelay.TotalMilliseconds);
                    return default;
                }
            });
        }

        if (options.CircuitBreaker.Enabled)
        {
            var cb = options.CircuitBreaker;
            builder.AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = cb.FailureRatio,
                MinimumThroughput = cb.MinimumThroughput,
                SamplingDuration = cb.SamplingDuration,
                BreakDuration = cb.BreakDuration,
                ShouldHandle = args => ValueTask.FromResult(
                    args.Outcome.Exception is TimeoutRejectedException ||
                    (args.Outcome.Exception is null && State(args.Context)?.LastError is { IsTransient: true })),
                OnOpened = args =>
                {
                    Logger.LogWarning("Integration {Integration}: circuit opened for {BreakDuration} after repeated failures",
                        Name, args.BreakDuration);
                    return default;
                },
                OnClosed = _ =>
                {
                    Logger.LogInformation("Integration {Integration}: circuit closed, calls go through again", Name);
                    return default;
                }
            });
        }

        if (options.Timeout > TimeSpan.Zero && options.Timeout != System.Threading.Timeout.InfiniteTimeSpan)
            builder.AddTimeout(options.Timeout);

        return builder.Build();
    }

    private static CallState? State(ResilienceContext context) =>
        context.Properties.TryGetValue(StateKey, out var state) ? state : null;

    private static bool ShouldRetry(ResilienceContext context, Exception? exception)
    {
        var state = State(context);
        if (state is null || !state.AllowRetry)
            return false;
        return exception switch
        {
            null => state.LastError is { IsTransient: true },
            TimeoutRejectedException => true,
            _ => false
        };
    }

    /// <summary>
    /// Runs one call: retries, circuit breaker and timeout around <paramref name="attempt"/>, exceptions turned
    /// into errors by <paramref name="owner"/>, then logs, traces and metrics.
    /// </summary>
    public async Task<Result<T, IntegrationError>> ExecuteAsync<T>(IntegrationBase owner, string operation,
        Func<CallState, CancellationToken, Task<Result<T, IntegrationError>>> attempt, bool allowRetry,
        CancellationToken cancellationToken)
    {
        var state = new CallState { AllowRetry = allowRetry };
        using var activity = IntegrationTelemetry.Source.StartActivity($"{Name} {operation}", ActivityKind.Client);
        activity?.SetTag("integration.name", Name);
        activity?.SetTag("integration.operation", operation);
        var started = Stopwatch.GetTimestamp();

        Result<T, IntegrationError> result;
        var context = ResilienceContextPool.Shared.Get(cancellationToken);
        context.Properties.Set(StateKey, state);
        try
        {
            result = await _pipeline.ExecuteAsync(static async (ctx, s) =>
            {
                s.State.LastError = null;
                s.State.Attempts++;
                Result<T, IntegrationError> r;
                try
                {
                    r = await s.Attempt(s.State, ctx.CancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ctx.CancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    r = Result<T, IntegrationError>.Failure(s.Owner.MapExceptionCore(ex));
                }

                if (r.IsFailure)
                    s.State.LastError = r.Error;
                return r;
            }, context, (State: state, Attempt: attempt, Owner: owner)).ConfigureAwait(false);
        }
        catch (TimeoutRejectedException ex)
        {
            result = Result<T, IntegrationError>.Failure(
                IntegrationError.Timeout($"No answer within {Options.Timeout} (attempt {state.Attempts})") with { Exception = ex });
        }
        catch (BrokenCircuitException ex)
        {
            result = Result<T, IntegrationError>.Failure(
                IntegrationError.Unavailable("Circuit is open after repeated failures; not calling until it closes",
                    "circuit_open") with { RetryAfter = ex.RetryAfter, Exception = ex });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Record(activity, operation, "canceled", null, started, state);
            throw;
        }
        finally
        {
            ResilienceContextPool.Shared.Return(context);
        }

        if (result.IsFailure)
        {
            var error = result.Error with { Integration = Name };
            result = Result<T, IntegrationError>.Failure(error);
            Record(activity, operation, "failure", error, started, state);
        }
        else
        {
            Record(activity, operation, "success", null, started, state);
        }

        return result;
    }

    private void Record(Activity? activity, string operation, string outcome, IntegrationError? error, long started, CallState state)
    {
        var elapsed = Stopwatch.GetElapsedTime(started);
        var tags = new TagList
        {
            { "integration.name", Name },
            { "integration.operation", operation },
            { "outcome", outcome }
        };
        if (error is not null)
            tags.Add("error.type", error.Kind.ToString());
        IntegrationTelemetry.Calls.Add(1, tags);
        IntegrationTelemetry.Duration.Record(elapsed.TotalSeconds, tags);

        if (activity is not null)
        {
            activity.SetTag("integration.attempts", state.Attempts);
            if (error is not null)
            {
                activity.SetStatus(ActivityStatusCode.Error, error.Message);
                activity.SetTag("error.type", error.Kind.ToString());
                if (error.StatusCode is { } status)
                    activity.SetTag("http.response.status_code", status);
            }
        }

        if (error is not null)
            Logger.LogWarning(error.Exception,
                "Integration {Integration} {Operation} failed after {Attempts} attempt(s) in {ElapsedMs} ms: {ErrorKind}{ErrorCode} {ErrorMessage}",
                Name, operation, state.Attempts, (long)elapsed.TotalMilliseconds, error.Kind,
                error.Code is null ? "" : $" ({error.Code})", error.Message);
        else if (outcome == "success")
            Logger.LogDebug("Integration {Integration} {Operation} succeeded in {ElapsedMs} ms ({Attempts} attempt(s))",
                Name, operation, (long)elapsed.TotalMilliseconds, state.Attempts);
    }
}

/// <summary>Builds one <see cref="IntegrationRuntime"/> per integration name, from its named options.</summary>
internal sealed class IntegrationRuntimeRegistry(IOptionsMonitor<IntegrationOptions> options, ILoggerFactory loggerFactory)
{
    private readonly ConcurrentDictionary<string, IntegrationRuntime> _runtimes = new(StringComparer.OrdinalIgnoreCase);

    public IntegrationRuntime Get(string name) =>
        _runtimes.GetOrAdd(name, static (n, s) => new IntegrationRuntime(n, s.options.Get(n), s.loggerFactory),
            (options, loggerFactory));
}
