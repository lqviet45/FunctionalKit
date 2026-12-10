using FunctionalKit.Core;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.Integrations;

/// <summary>
/// Shared base of every integration: name, settings, logger, and <see cref="RunAsync{T}"/>, which wraps a call in
/// the integration's retries, timeout and circuit breaker, turns exceptions into <see cref="IntegrationError"/>s
/// and records logs, traces and metrics. Inherit <see cref="IntegrationBase{TRequest,TResponse}"/> or
/// <see cref="HttpIntegration{TRequest,TResponse}"/> rather than this class.
/// </summary>
public abstract class IntegrationBase : IIntegration
{
    private IntegrationRuntime? _runtime;

    /// <inheritdoc />
    public string Name => _runtime?.Name ?? IntegrationNames.For(GetType());

    /// <summary>This integration's settings from <c>FunctionalKit:Integrations:{Name}</c>.</summary>
    protected IntegrationOptions Options => Runtime.Options;

    /// <summary>A logger named <c>FunctionalKit.Integrations.{Name}</c>.</summary>
    protected ILogger Logger => Runtime.Logger;

    internal IntegrationRuntime Runtime => _runtime ?? throw new InvalidOperationException(
        $"{GetType().Name} was created with 'new'. Integrations get their settings from dependency injection: " +
        $"inject it (AddFunctionalKit() registers it), or register it with services.AddIntegration<{GetType().Name}>().");

    internal virtual void Attach(IntegrationRuntime runtime, IServiceProvider services) => _runtime = runtime;

    /// <summary>
    /// Runs <paramref name="attempt"/> with this integration's retries (transient errors only, and only when
    /// <paramref name="canRetry"/>), circuit breaker and per-attempt timeout. Exceptions other than cancellation
    /// become errors through <see cref="MapException"/>.
    /// </summary>
    protected Task<Result<T, IntegrationError>> RunAsync<T>(string operation,
        Func<CancellationToken, Task<Result<T, IntegrationError>>> attempt, bool canRetry = true,
        CancellationToken cancellationToken = default) =>
        Runtime.ExecuteAsync(this, operation, (_, ct) => attempt(ct), canRetry, cancellationToken);

    internal IntegrationError MapExceptionCore(Exception exception) => MapException(exception) with { Exception = exception };

    /// <summary>
    /// Turns an exception thrown by a call into an error. By default: <see cref="HttpRequestException"/> and
    /// <see cref="IOException"/> are <see cref="IntegrationErrorKind.Unavailable"/> (transient),
    /// <see cref="TimeoutException"/> is <see cref="IntegrationErrorKind.Timeout"/>,
    /// <see cref="IntegrationAuthException"/> is <see cref="IntegrationErrorKind.Unauthorized"/>, anything else is
    /// <see cref="IntegrationErrorKind.Unexpected"/>. Override it to map an SDK's exceptions.
    /// </summary>
    protected virtual IntegrationError MapException(Exception exception) => exception switch
    {
        IntegrationAuthException auth => IntegrationError.Unauthorized(auth.Message) with { IsTransient = auth.IsTransient },
        HttpRequestException { StatusCode: { } status } http => new IntegrationError(IntegrationError.KindFor(status),
            $"HTTP {(int)status}: {http.Message}") { StatusCode = (int)status },
        HttpRequestException http => new IntegrationError(IntegrationErrorKind.Unavailable,
            $"Request failed: {http.Message}") { StatusCode = (int?)http.StatusCode },
        IOException io => IntegrationError.Unavailable($"Connection failed: {io.Message}"),
        TimeoutException timeout => IntegrationError.Timeout(timeout.Message),
        System.Text.Json.JsonException json => IntegrationError.Unexpected($"The answer is not the JSON expected: {json.Message}"),
        _ => IntegrationError.Unexpected($"{exception.GetType().Name}: {exception.Message}")
    };
}

/// <summary>
/// Base class for an integration that is not plain HTTP, for example one that uses a provider's SDK. Override
/// <see cref="ExecuteAsync"/>; the base class adds retries, timeout, circuit breaker, error mapping, logs and
/// OpenTelemetry.
/// <code>
/// public sealed class StripeRefunds(StripeClient stripe) : IntegrationBase&lt;RefundRequest, Refund&gt;
/// {
///     protected override async Task&lt;Result&lt;Refund, IntegrationError&gt;&gt; ExecuteAsync(RefundRequest r, CancellationToken ct) =&gt;
///         Result&lt;Refund, IntegrationError&gt;.Success(await new RefundService(stripe).CreateAsync(..., cancellationToken: ct));
///
///     protected override IntegrationError MapException(Exception ex) =&gt; ex is StripeException s
///         ? IntegrationError.Rejected(s.Message, s.StripeError?.Code) : base.MapException(ex);
/// }
/// </code>
/// </summary>
public abstract class IntegrationBase<TRequest, TResponse> : IntegrationBase, IIntegration<TRequest, TResponse>
{
    /// <inheritdoc />
    public Task<Result<TResponse, IntegrationError>> CallAsync(TRequest request, CancellationToken cancellationToken = default) =>
        Runtime.ExecuteAsync(this, OperationName(request), (_, ct) => ExecuteAsync(request, ct), CanRetry(request), cancellationToken);

    /// <summary>
    /// Makes one attempt. Return a failure for an answer that means "no"; throwing is fine for transport problems,
    /// which <see cref="IntegrationBase.MapException"/> turns into errors.
    /// </summary>
    protected abstract Task<Result<TResponse, IntegrationError>> ExecuteAsync(TRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Whether a transient failure of <paramref name="request"/> may be retried. Default true; return false for
    /// operations that are not safe to repeat, such as a payment without an idempotency key.
    /// </summary>
    protected virtual bool CanRetry(TRequest request) => true;

    /// <summary>Operation name in logs, traces and metrics. Default: the request type's name.</summary>
    protected virtual string OperationName(TRequest request) => typeof(TRequest).Name;
}

/// <summary>Thrown when an integration cannot authenticate, for example when an OAuth2 token request fails.</summary>
public sealed class IntegrationAuthException(string message, bool isTransient = false, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>True when trying again may work, for example when the token endpoint answered 503.</summary>
    public bool IsTransient { get; } = isTransient;
}
