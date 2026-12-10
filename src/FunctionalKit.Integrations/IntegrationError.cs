using System.Net;

namespace FunctionalKit.Integrations;

/// <summary>What went wrong in a call to a third party, independent of the transport.</summary>
public enum IntegrationErrorKind
{
    /// <summary>The request was rejected as invalid (HTTP 400, 422).</summary>
    Validation,

    /// <summary>Missing or wrong credentials (HTTP 401), or not allowed (HTTP 403).</summary>
    Unauthorized,

    /// <summary>The resource does not exist (HTTP 404, 410).</summary>
    NotFound,

    /// <summary>The request conflicts with the current state, for example a duplicate (HTTP 409, 412).</summary>
    Conflict,

    /// <summary>Too many requests (HTTP 429). Transient.</summary>
    RateLimited,

    /// <summary>No answer in time. Transient.</summary>
    Timeout,

    /// <summary>The third party is down or unreachable (HTTP 5xx, connection errors, open circuit). Transient.</summary>
    Unavailable,

    /// <summary>The third party answered, but refused the operation for a business reason (for example a declined card).</summary>
    Rejected,

    /// <summary>Anything else, for example an answer that could not be read.</summary>
    Unexpected
}

/// <summary>
/// The failure side of every integration call: <c>Result&lt;TResponse, IntegrationError&gt;</c>.
/// </summary>
/// <param name="Kind">What went wrong.</param>
/// <param name="Message">A message for logs and developers; it never contains credentials.</param>
public sealed record IntegrationError(IntegrationErrorKind Kind, string Message)
{
    /// <summary>The integration that failed, for example <c>Momo</c>. Set by the base class.</summary>
    public string? Integration { get; init; }

    /// <summary>The HTTP status code, when the call was HTTP and an answer came back.</summary>
    public int? StatusCode { get; init; }

    /// <summary>The third party's own error code, when the mapping found one.</summary>
    public string? Code { get; init; }

    /// <summary>When the third party asked to wait before trying again (HTTP <c>Retry-After</c>).</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>The exception behind the error, if any. Not serialized into messages.</summary>
    public Exception? Exception { get; init; }

    /// <summary>
    /// True when trying again later may succeed. Defaults from <see cref="Kind"/>: RateLimited, Timeout and
    /// Unavailable are transient. Only transient errors are retried.
    /// </summary>
    public bool IsTransient { get; init; } = Kind is IntegrationErrorKind.RateLimited or IntegrationErrorKind.Timeout
        or IntegrationErrorKind.Unavailable;

    /// <summary>A <see cref="IntegrationErrorKind.Validation"/> error.</summary>
    public static IntegrationError Validation(string message, string? code = null) => new(IntegrationErrorKind.Validation, message) { Code = code };

    /// <summary>An <see cref="IntegrationErrorKind.Unauthorized"/> error.</summary>
    public static IntegrationError Unauthorized(string message, string? code = null) => new(IntegrationErrorKind.Unauthorized, message) { Code = code };

    /// <summary>A <see cref="IntegrationErrorKind.NotFound"/> error.</summary>
    public static IntegrationError NotFound(string message, string? code = null) => new(IntegrationErrorKind.NotFound, message) { Code = code };

    /// <summary>A <see cref="IntegrationErrorKind.Conflict"/> error.</summary>
    public static IntegrationError Conflict(string message, string? code = null) => new(IntegrationErrorKind.Conflict, message) { Code = code };

    /// <summary>A <see cref="IntegrationErrorKind.Rejected"/> error: the third party said no for a business reason.</summary>
    public static IntegrationError Rejected(string message, string? code = null) => new(IntegrationErrorKind.Rejected, message) { Code = code };

    /// <summary>An <see cref="IntegrationErrorKind.Unavailable"/> error (transient).</summary>
    public static IntegrationError Unavailable(string message, string? code = null) => new(IntegrationErrorKind.Unavailable, message) { Code = code };

    /// <summary>A <see cref="IntegrationErrorKind.Timeout"/> error (transient).</summary>
    public static IntegrationError Timeout(string message) => new(IntegrationErrorKind.Timeout, message);

    /// <summary>An <see cref="IntegrationErrorKind.Unexpected"/> error.</summary>
    public static IntegrationError Unexpected(string message, Exception? exception = null) =>
        new(IntegrationErrorKind.Unexpected, message) { Exception = exception };

    /// <summary>The kind an HTTP status code maps to.</summary>
    public static IntegrationErrorKind KindFor(HttpStatusCode status) => (int)status switch
    {
        400 or 422 => IntegrationErrorKind.Validation,
        401 or 403 => IntegrationErrorKind.Unauthorized,
        404 or 410 => IntegrationErrorKind.NotFound,
        409 or 412 => IntegrationErrorKind.Conflict,
        408 => IntegrationErrorKind.Timeout,
        429 => IntegrationErrorKind.RateLimited,
        >= 500 => IntegrationErrorKind.Unavailable,
        _ => IntegrationErrorKind.Unexpected
    };

    /// <summary>
    /// An error for an HTTP answer that is not a success, with the status code, <c>Retry-After</c> and the
    /// start of the body in the message.
    /// </summary>
    public static IntegrationError FromHttp(HttpStatusCode status, string? body = null, TimeSpan? retryAfter = null)
    {
        var snippet = string.IsNullOrWhiteSpace(body) ? "" : ": " + Truncate(body.Trim(), 500);
        return new IntegrationError(KindFor(status), $"HTTP {(int)status} {status}{snippet}")
        {
            StatusCode = (int)status,
            RetryAfter = retryAfter
        };
    }

    /// <inheritdoc />
    public override string ToString() =>
        $"{(Integration is null ? "" : Integration + ": ")}{Kind}{(Code is null ? "" : $" ({Code})")}: {Message}";

    internal static string Truncate(string value, int max) => value.Length <= max ? value : value[..max] + "...";
}
