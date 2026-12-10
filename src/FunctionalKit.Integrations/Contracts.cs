using FunctionalKit.Core;
using FunctionalKit.Core.Messaging;

namespace FunctionalKit.Integrations;

/// <summary>Any third-party integration. Its <see cref="Name"/> selects its settings in <c>FunctionalKit:Integrations:{Name}</c>.</summary>
public interface IIntegration
{
    /// <summary>The integration's name, for example <c>Momo</c>.</summary>
    string Name { get; }
}

/// <summary>
/// The standard adapter contract: one call to a third party, which never throws for a failed call and returns
/// the answer or an <see cref="IntegrationError"/>.
/// </summary>
/// <typeparam name="TRequest">What the application sends.</typeparam>
/// <typeparam name="TResponse">What the application gets back.</typeparam>
public interface IIntegration<in TRequest, TResponse> : IIntegration
{
    /// <summary>
    /// Calls the third party, with the integration's retries, timeout and circuit breaker. Cancelling
    /// <paramref name="cancellationToken"/> throws <see cref="OperationCanceledException"/>; every other failure
    /// is returned.
    /// </summary>
    Task<Result<TResponse, IntegrationError>> CallAsync(TRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// A ready-made HTTP integration configured only from <c>FunctionalKit:Integrations:{Name}</c> (base URL, auth,
/// headers, timeout, retries). Inject it by name:
/// <c>[FromKeyedServices("Weather")] IHttpIntegration weather</c>.
/// Paths are relative to the base URL; JSON uses the web defaults (camelCase).
/// </summary>
public interface IHttpIntegration : IIntegration
{
    /// <summary>GET <paramref name="path"/> and read the JSON answer as <typeparamref name="T"/>.</summary>
    Task<Result<T, IntegrationError>> GetAsync<T>(string path, CancellationToken cancellationToken = default);

    /// <summary>POST <paramref name="body"/> as JSON. Not retried unless an <c>Idempotency-Key</c> header is set
    /// (use <see cref="SendAsync{T}"/>) or <c>Retry:RetryUnsafeMethods</c> is true.</summary>
    Task<Result<T, IntegrationError>> PostAsync<T>(string path, object? body, CancellationToken cancellationToken = default);

    /// <summary>PUT <paramref name="body"/> as JSON.</summary>
    Task<Result<T, IntegrationError>> PutAsync<T>(string path, object? body, CancellationToken cancellationToken = default);

    /// <summary>PATCH <paramref name="body"/> as JSON. Not retried by default, like POST.</summary>
    Task<Result<T, IntegrationError>> PatchAsync<T>(string path, object? body, CancellationToken cancellationToken = default);

    /// <summary>DELETE <paramref name="path"/>. Use <see cref="Unit"/> when the answer has no body.</summary>
    Task<Result<T, IntegrationError>> DeleteAsync<T>(string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a request built by <paramref name="requestFactory"/>, called again for each attempt (a request
    /// cannot be sent twice). Reads the answer as <typeparamref name="T"/>: JSON, or <see cref="string"/>,
    /// <see cref="byte"/>[] or <see cref="Unit"/>.
    /// </summary>
    Task<Result<T, IntegrationError>> SendAsync<T>(Func<HttpRequestMessage> requestFactory, CancellationToken cancellationToken = default);
}

/// <summary>
/// Names an integration and optionally gives its default base URL. Without it, the name is the class name
/// without an <c>Integration</c>, <c>Adapter</c> or <c>Client</c> suffix.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class IntegrationAttribute(string name) : Attribute
{
    /// <summary>The integration's name, used in <c>FunctionalKit:Integrations:{Name}</c>.</summary>
    public string Name { get; } = name;

    /// <summary>Base URL used when the configuration sets none, for example a provider's production endpoint.</summary>
    public string? BaseUrl { get; init; }
}

/// <summary>Opts a class out of automatic registration by <c>AddFunctionalKit()</c>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SkipIntegrationDiscoveryAttribute : Attribute;

/// <summary>Integration names, the configuration section and HttpClient names used for them.</summary>
public static class IntegrationNames
{
    /// <summary>The configuration section holding every integration: <c>FunctionalKit:Integrations</c>.</summary>
    public const string Section = "FunctionalKit:Integrations";

    private static readonly string[] Suffixes = ["Integration", "Adapter", "Client"];

    /// <summary>
    /// The name of an integration class: <see cref="IntegrationAttribute.Name"/>, else the class name without its
    /// suffix, for example <c>MomoPaymentIntegration</c> → <c>MomoPayment</c>.
    /// </summary>
    public static string For(Type type)
    {
        if (type.GetCustomAttributes(typeof(IntegrationAttribute), false).FirstOrDefault() is IntegrationAttribute attribute)
            return attribute.Name;
        var name = type.Name;
        var tick = name.IndexOf('`');
        if (tick > 0)
            name = name[..tick];
        foreach (var suffix in Suffixes)
        {
            if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal))
                return name[..^suffix.Length];
        }

        return name;
    }

    /// <summary>The configuration path of an integration's settings, for example <c>FunctionalKit:Integrations:Momo</c>.</summary>
    public static string SectionFor(string name) => $"{Section}:{name}";

    /// <summary>
    /// The <see cref="System.Net.Http.IHttpClientFactory"/> client name of an HTTP integration. Use it to customise
    /// the client, for example <c>services.AddHttpClient(IntegrationNames.HttpClientFor("Momo")).ConfigurePrimaryHttpMessageHandler(...)</c>.
    /// </summary>
    public static string HttpClientFor(string name) => $"FunctionalKit.Integrations.{name}";

    internal static string TokenClientFor(string name) => $"FunctionalKit.Integrations.{name}.Token";
}
