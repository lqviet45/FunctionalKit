using System.Net.Http.Json;
using System.Text.Json;
using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Integrations;

/// <summary>
/// Base class for an HTTP integration: build the request, and the base class sends it with the configured base
/// URL, auth, headers, retries, timeout and circuit breaker, then reads the JSON answer or maps the error.
/// <code>
/// [Integration("Momo", BaseUrl = "https://payment.momo.vn")]
/// public sealed class MomoPayment : HttpIntegration&lt;CreatePayment, PaymentResult&gt;
/// {
///     protected override HttpRequestMessage BuildRequest(CreatePayment r) =&gt; Post("v2/gateway/api/create", r);
/// }
/// </code>
/// Override <see cref="PrepareRequestAsync"/> to sign requests, <see cref="ReadResponseAsync"/> or
/// <see cref="MapErrorAsync"/> to read a provider's own response or error format.
/// </summary>
public abstract class HttpIntegration<TRequest, TResponse> : IntegrationBase, IIntegration<TRequest, TResponse>
{
    private HttpClient? _http;

    /// <summary>The configured client: base address, default headers and auth are already set.</summary>
    protected HttpClient Http => _http ?? throw new InvalidOperationException(
        $"{GetType().Name} has no HttpClient yet: resolve it from dependency injection.");

    /// <summary>JSON settings for request and response bodies. Default: web defaults (camelCase, case-insensitive).</summary>
    protected virtual JsonSerializerOptions JsonOptions => IntegrationHttp.DefaultJson;

    internal override void Attach(IntegrationRuntime runtime, IServiceProvider services)
    {
        base.Attach(runtime, services);
        _http = services.GetRequiredService<IHttpClientFactory>().CreateClient(IntegrationNames.HttpClientFor(runtime.Name));
    }

    /// <inheritdoc />
    public Task<Result<TResponse, IntegrationError>> CallAsync(TRequest request, CancellationToken cancellationToken = default) =>
        Runtime.ExecuteAsync(this, OperationName(request), async (state, ct) =>
        {
            using var message = BuildRequest(request);
            state.AllowRetry = CanRetry(request) && IntegrationHttp.IsSafeToRetry(message, Options);
            await PrepareRequestAsync(message, request, ct).ConfigureAwait(false);
            using var response = await Http.SendAsync(message, ct).ConfigureAwait(false);
            return await ReadResponseAsync(response, request, ct).ConfigureAwait(false);
        }, allowRetry: true, cancellationToken);

    /// <summary>Builds the request for one attempt. Use <see cref="Get"/>, <see cref="Post"/> and the other helpers.</summary>
    protected abstract HttpRequestMessage BuildRequest(TRequest request);

    /// <summary>
    /// Last change to a request before it is sent, for example adding a signature computed from the body. The
    /// configured auth (API key, bearer, OAuth2) is added after this.
    /// </summary>
    protected virtual ValueTask PrepareRequestAsync(HttpRequestMessage message, TRequest request, CancellationToken cancellationToken) => default;

    /// <summary>
    /// Turns the answer into a result. By default a success status is read with <see cref="ReadContentAsync{T}"/>
    /// and any other status goes to <see cref="MapErrorAsync"/>. Override it for providers that answer 200 with an
    /// error code in the body.
    /// </summary>
    protected virtual async Task<Result<TResponse, IntegrationError>> ReadResponseAsync(HttpResponseMessage response,
        TRequest request, CancellationToken cancellationToken) =>
        response.IsSuccessStatusCode
            ? await ReadContentAsync<TResponse>(response, cancellationToken).ConfigureAwait(false)
            : Result<TResponse, IntegrationError>.Failure(await MapErrorAsync(response, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// The error for an answer that is not a success. Default: kind from the status code, <c>Retry-After</c>, and the
    /// start of the body in the message. Override it to read the provider's error code.
    /// </summary>
    protected virtual Task<IntegrationError> MapErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        IntegrationHttp.DefaultErrorAsync(response, cancellationToken);

    /// <summary>Reads the body as JSON, or as <see cref="string"/>, <see cref="byte"/>[] or <see cref="Unit"/>.</summary>
    protected Task<Result<T, IntegrationError>> ReadContentAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken) =>
        IntegrationHttp.ReadContentAsync<T>(response, JsonOptions, cancellationToken);

    /// <summary>
    /// Whether a transient failure may be retried. Default true; on top of this, POST and PATCH are only retried
    /// with an <c>Idempotency-Key</c> header or <c>Retry:RetryUnsafeMethods</c>.
    /// </summary>
    protected virtual bool CanRetry(TRequest request) => true;

    /// <summary>Operation name in logs, traces and metrics. Default: the request type's name.</summary>
    protected virtual string OperationName(TRequest request) => typeof(TRequest).Name;

    /// <summary>A GET request. <paramref name="path"/> is relative to the base URL.</summary>
    protected HttpRequestMessage Get(string path) => IntegrationHttp.Create(HttpMethod.Get, path, null, false, JsonOptions);

    /// <summary>A POST request with <paramref name="body"/> as JSON.</summary>
    protected HttpRequestMessage Post(string path, object? body) => IntegrationHttp.Create(HttpMethod.Post, path, body, true, JsonOptions);

    /// <summary>A PUT request with <paramref name="body"/> as JSON.</summary>
    protected HttpRequestMessage Put(string path, object? body) => IntegrationHttp.Create(HttpMethod.Put, path, body, true, JsonOptions);

    /// <summary>A PATCH request with <paramref name="body"/> as JSON.</summary>
    protected HttpRequestMessage Patch(string path, object? body) => IntegrationHttp.Create(HttpMethod.Patch, path, body, true, JsonOptions);

    /// <summary>A DELETE request.</summary>
    protected HttpRequestMessage Delete(string path) => IntegrationHttp.Create(HttpMethod.Delete, path, null, false, JsonOptions);
}

/// <summary>The ready-made <see cref="IHttpIntegration"/>, configured only from <c>FunctionalKit:Integrations:{Name}</c>.</summary>
internal sealed class ConfiguredHttpIntegration : IntegrationBase, IHttpIntegration
{
    private HttpClient? _http;

    internal override void Attach(IntegrationRuntime runtime, IServiceProvider services)
    {
        base.Attach(runtime, services);
        _http = services.GetRequiredService<IHttpClientFactory>().CreateClient(IntegrationNames.HttpClientFor(runtime.Name));
    }

    public Task<Result<T, IntegrationError>> GetAsync<T>(string path, CancellationToken cancellationToken = default) =>
        Send<T>(HttpMethod.Get, path, null, false, cancellationToken);

    public Task<Result<T, IntegrationError>> PostAsync<T>(string path, object? body, CancellationToken cancellationToken = default) =>
        Send<T>(HttpMethod.Post, path, body, true, cancellationToken);

    public Task<Result<T, IntegrationError>> PutAsync<T>(string path, object? body, CancellationToken cancellationToken = default) =>
        Send<T>(HttpMethod.Put, path, body, true, cancellationToken);

    public Task<Result<T, IntegrationError>> PatchAsync<T>(string path, object? body, CancellationToken cancellationToken = default) =>
        Send<T>(HttpMethod.Patch, path, body, true, cancellationToken);

    public Task<Result<T, IntegrationError>> DeleteAsync<T>(string path, CancellationToken cancellationToken = default) =>
        Send<T>(HttpMethod.Delete, path, null, false, cancellationToken);

    private Task<Result<T, IntegrationError>> Send<T>(HttpMethod method, string path, object? body, bool hasBody,
        CancellationToken cancellationToken) =>
        SendCore<T>(method.Method, () => IntegrationHttp.Create(method, path, body, hasBody, IntegrationHttp.DefaultJson), cancellationToken);

    public Task<Result<T, IntegrationError>> SendAsync<T>(Func<HttpRequestMessage> requestFactory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requestFactory);
        return SendCore<T>("HTTP", requestFactory, cancellationToken);
    }

    private Task<Result<T, IntegrationError>> SendCore<T>(string operation, Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken)
    {
        return Runtime.ExecuteAsync(this, operation, async (state, ct) =>
        {
            using var message = requestFactory();
            state.AllowRetry = IntegrationHttp.IsSafeToRetry(message, Options);
            using var response = await _http!.SendAsync(message, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? await IntegrationHttp.ReadContentAsync<T>(response, IntegrationHttp.DefaultJson, ct).ConfigureAwait(false)
                : Result<T, IntegrationError>.Failure(await IntegrationHttp.DefaultErrorAsync(response, ct).ConfigureAwait(false));
        }, allowRetry: true, cancellationToken);
    }
}

/// <summary>HTTP helpers shared by the HTTP integrations.</summary>
internal static class IntegrationHttp
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    public static readonly JsonSerializerOptions DefaultJson = new(JsonSerializerDefaults.Web);

    public static HttpRequestMessage Create(HttpMethod method, string path, object? body, bool hasBody, JsonSerializerOptions json)
    {
        var message = new HttpRequestMessage(method, RelativeUri(path));
        if (hasBody && body is not null)
            message.Content = body is HttpContent content ? content : JsonContent.Create(body, body.GetType(), options: json);
        return message;
    }

    /// <summary>
    /// A path relative to the base URL. A leading '/' is dropped so that <c>/orders</c> stays under
    /// <c>https://api.example.com/v1/</c> instead of replacing <c>/v1</c>. Absolute URLs are kept.
    /// </summary>
    public static Uri RelativeUri(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Uri.TryCreate(path, UriKind.Absolute, out var absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
            return absolute;
        return new Uri(path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) ? path[1..] : path, UriKind.Relative);
    }

    /// <summary>The base address with a trailing '/', so relative paths are appended to it.</summary>
    public static Uri BaseAddress(string baseUrl) => new(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/", UriKind.Absolute);

    public static bool IsSafeToRetry(HttpRequestMessage message, IntegrationOptions options)
    {
        if (options.Retry.RetryUnsafeMethods || message.Headers.Contains(IdempotencyKeyHeader))
            return true;
        var method = message.Method;
        return method == HttpMethod.Get || method == HttpMethod.Head || method == HttpMethod.Options ||
               method == HttpMethod.Put || method == HttpMethod.Delete || method == HttpMethod.Trace;
    }

    public static async Task<Result<T, IntegrationError>> ReadContentAsync<T>(HttpResponseMessage response,
        JsonSerializerOptions json, CancellationToken cancellationToken)
    {
        if (typeof(T) == typeof(Unit))
            return Result<T, IntegrationError>.Success((T)(object)Unit.Value);
        if (typeof(T) == typeof(string))
            return Result<T, IntegrationError>.Success((T)(object)await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        if (typeof(T) == typeof(byte[]))
            return Result<T, IntegrationError>.Success((T)(object)await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false));

        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
            return Result<T, IntegrationError>.Failure(IntegrationError.Unexpected(
                $"HTTP {(int)response.StatusCode} with an empty body; expected JSON for {typeof(T).Name}. Use Unit as the response type when there is no body.")
                with { StatusCode = (int)response.StatusCode });
        try
        {
            var value = JsonSerializer.Deserialize<T>(text, json);
            return value is null
                ? Result<T, IntegrationError>.Failure(IntegrationError.Unexpected($"The answer was JSON null; expected {typeof(T).Name}")
                    with { StatusCode = (int)response.StatusCode })
                : Result<T, IntegrationError>.Success(value);
        }
        catch (JsonException ex)
        {
            return Result<T, IntegrationError>.Failure(IntegrationError.Unexpected(
                $"The answer is not valid JSON for {typeof(T).Name}: {ex.Message} Body: {IntegrationError.Truncate(text, 300)}", ex)
                with { StatusCode = (int)response.StatusCode });
        }
    }

    public static async Task<IntegrationError> DefaultErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? body = null;
        try
        {
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The status code is enough.
        }

        return IntegrationError.FromHttp(response.StatusCode, body, RetryAfter(response));
    }

    public static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
            return delta;
        if (header?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }
}
