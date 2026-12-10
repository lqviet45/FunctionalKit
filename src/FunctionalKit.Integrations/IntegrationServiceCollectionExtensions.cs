using System.Reflection;
using FunctionalKit.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace FunctionalKit.Integrations;

/// <summary>
/// Registers integrations. With FunctionalKit.Hosting, <c>AddFunctionalKit()</c> already does this for every
/// integration class in the application and every entry of <c>FunctionalKit:Integrations</c>; use these methods
/// without it, or to add code settings.
/// </summary>
public static class IntegrationServiceCollectionExtensions
{
    /// <summary>
    /// Registers integration <typeparamref name="T"/> (as itself, as each <see cref="IIntegration{TRequest,TResponse}"/>
    /// it implements, and as a keyed <see cref="IIntegration"/>), with settings from
    /// <c>FunctionalKit:Integrations:{Name}</c> and then <paramref name="configure"/>.
    /// </summary>
    public static IServiceCollection AddIntegration<T>(this IServiceCollection services, Action<IntegrationOptions>? configure = null)
        where T : IntegrationBase =>
        services.AddIntegration(typeof(T), configure);

    /// <inheritdoc cref="AddIntegration{T}"/>
    public static IServiceCollection AddIntegration(this IServiceCollection services, Type type, Action<IntegrationOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!typeof(IntegrationBase).IsAssignableFrom(type) || type.IsAbstract || type.ContainsGenericParameters)
            throw new ArgumentException($"{type.Name} must be a concrete class deriving from IntegrationBase<TRequest, TResponse> or HttpIntegration<TRequest, TResponse>.", nameof(type));

        var registrations = Core(services);
        var name = IntegrationNames.For(type);
        if (registrations.Types.TryGetValue(name, out var existing) && existing != type)
            throw new InvalidOperationException(
                $"Two integrations are named \"{name}\": {existing.FullName} and {type.FullName}. " +
                $"Fix: give one of them another name with [Integration(\"OtherName\")].");

        if (configure is not null)
            services.Configure(name, configure);
        if (existing is not null)
            return services;

        registrations.Types[name] = type;
        var isHttp = IsHttp(type);
        AddOptions(services, registrations, name, isHttp, type.GetCustomAttribute<IntegrationAttribute>(false)?.BaseUrl);
        if (isHttp)
            AddHttpClients(services, registrations, name);

        services.AddTransient(type, sp =>
        {
            var instance = (IntegrationBase)ActivatorUtilities.CreateInstance(sp, type);
            instance.Attach(sp.GetRequiredService<IntegrationRuntimeRegistry>().Get(name), sp);
            return instance;
        });
        foreach (var contract in type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IIntegration<,>)))
            services.AddTransient(contract, sp => sp.GetRequiredService(type));
        services.AddKeyedTransient<IIntegration>(name, (sp, _) => (IIntegration)sp.GetRequiredService(type));
        return services;
    }

    /// <summary>
    /// Registers a ready-made <see cref="IHttpIntegration"/> named <paramref name="name"/>, injected with
    /// <c>[FromKeyedServices("name")] IHttpIntegration</c>. Settings come from <c>FunctionalKit:Integrations:{name}</c>
    /// and then <paramref name="configure"/>.
    /// </summary>
    public static IServiceCollection AddHttpIntegration(this IServiceCollection services, string name, Action<IntegrationOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var registrations = Core(services);
        if (configure is not null)
            services.Configure(name, configure);
        if (!registrations.Configured.Add(name))
            return services;

        if (!registrations.Types.ContainsKey(name))
            AddOptions(services, registrations, name, isHttp: true, defaultBaseUrl: null);
        AddHttpClients(services, registrations, name);
        services.AddKeyedTransient<IHttpIntegration>(name, (sp, _) =>
        {
            var instance = new ConfiguredHttpIntegration();
            instance.Attach(sp.GetRequiredService<IntegrationRuntimeRegistry>().Get(name), sp);
            return instance;
        });
        services.TryAddKeyedTransient<IIntegration>(name, (sp, key) => sp.GetRequiredKeyedService<IHttpIntegration>(key));
        return services;
    }

    /// <summary>
    /// Registers every integration class in <paramref name="assemblies"/> (default: the application's assemblies
    /// that reference FunctionalKit.Integrations) and a ready-made <see cref="IHttpIntegration"/> for every entry of
    /// <c>FunctionalKit:Integrations</c> that no class is named after.
    /// </summary>
    public static IServiceCollection AddFunctionalKitIntegrations(this IServiceCollection services, IConfiguration configuration,
        params IEnumerable<Assembly> assemblies)
    {
        var list = assemblies.ToList();
        return services.AddFunctionalKitIntegrations(configuration,
            list.Count == 0 ? IntegrationDiscovery.FindTypes() : IntegrationDiscovery.FindTypes(list));
    }

    internal static IServiceCollection AddFunctionalKitIntegrations(this IServiceCollection services, IConfiguration configuration,
        IEnumerable<Type> types)
    {
        Core(services);
        foreach (var type in types)
            services.AddIntegration(type);
        var registrations = Core(services);
        foreach (var name in IntegrationDiscovery.ConfiguredNames(configuration))
        {
            if (!registrations.Types.ContainsKey(name))
                services.AddHttpIntegration(name);
        }

        return services;
    }

    /// <summary>The names registered so far, for the startup log.</summary>
    internal static IReadOnlyCollection<string> RegisteredNames(IServiceCollection services) =>
        services.FirstOrDefault(d => d.ServiceType == typeof(IntegrationRegistrations))?.ImplementationInstance is IntegrationRegistrations r
            ? r.Types.Keys.Concat(r.Configured).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    private static IntegrationRegistrations Core(IServiceCollection services)
    {
        if (services.FirstOrDefault(d => d.ServiceType == typeof(IntegrationRegistrations))?.ImplementationInstance is IntegrationRegistrations existing)
            return existing;

        var registrations = new IntegrationRegistrations();
        services.AddSingleton(registrations);
        services.AddHttpClient();
        services.AddLogging();
        services.TryAddSingleton<IntegrationRuntimeRegistry>();
        services.AddSingleton<IValidateOptions<IntegrationOptions>>(new IntegrationOptionsValidation(registrations));
        return registrations;
    }

    private static void AddOptions(IServiceCollection services, IntegrationRegistrations registrations, string name, bool isHttp,
        string? defaultBaseUrl)
    {
        registrations.Http[name] = isHttp;
        var builder = services.AddOptions<IntegrationOptions>(name).BindConfiguration(IntegrationNames.SectionFor(name));
        if (defaultBaseUrl is not null)
            builder.PostConfigure(o => o.BaseUrl ??= defaultBaseUrl);
        builder.ValidateOnStart();
    }

    private static void AddHttpClients(IServiceCollection services, IntegrationRegistrations registrations, string name)
    {
        if (!registrations.HttpClients.Add(name))
            return;
        services.AddHttpClient(IntegrationNames.HttpClientFor(name))
            .ConfigureHttpClient((sp, client) => Configure(sp, name, client, System.Threading.Timeout.InfiniteTimeSpan))
            .AddHttpMessageHandler(sp => new IntegrationAuthHandler(
                sp.GetRequiredService<IntegrationRuntimeRegistry>().Get(name), sp.GetRequiredService<IHttpClientFactory>()));
        services.AddHttpClient(IntegrationNames.TokenClientFor(name))
            .ConfigureHttpClient((sp, client) => Configure(sp, name, client, null));
    }

    private static void Configure(IServiceProvider services, string name, HttpClient client, TimeSpan? timeout)
    {
        var options = services.GetRequiredService<IntegrationRuntimeRegistry>().Get(name).Options;
        if (options.BaseUrl is { } baseUrl && Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
            client.BaseAddress = IntegrationHttp.BaseAddress(baseUrl);
        client.Timeout = timeout ?? (options.Timeout > TimeSpan.Zero ? options.Timeout : TimeSpan.FromSeconds(100));
    }

    internal static bool IsHttp(Type type)
    {
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(HttpIntegration<,>))
                return true;
        }

        return false;
    }
}

/// <summary>What has been registered, kept in the service collection.</summary>
internal sealed class IntegrationRegistrations
{
    public Dictionary<string, Type> Types { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Configured { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, bool> Http { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> HttpClients { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Checks each registered integration's final settings (configuration, attribute and code) at startup.</summary>
internal sealed class IntegrationOptionsValidation(IntegrationRegistrations registrations) : IValidateOptions<IntegrationOptions>
{
    public ValidateOptionsResult Validate(string? name, IntegrationOptions options)
    {
        if (name is null || !registrations.Http.TryGetValue(name, out var isHttp))
            return ValidateOptionsResult.Skip;
        var problems = IntegrationOptionsChecks.Check(name, options, isHttp, requireBaseUrl: true).ToList();
        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}

/// <summary>The checks behind every integration setting, written like the rest of FunctionalKit's startup errors.</summary>
internal static class IntegrationOptionsChecks
{
    public static IEnumerable<string> Check(string name, IntegrationOptions o, bool isHttp, bool requireBaseUrl)
    {
        var path = IntegrationNames.SectionFor(name);
        if (isHttp)
        {
            if (string.IsNullOrWhiteSpace(o.BaseUrl))
            {
                if (requireBaseUrl)
                    yield return $"Integration \"{name}\" has no base URL.\n" +
                                 FunctionalKitConfigurationMessages.SettingFix($"{path}:BaseUrl", "https://api.example.com/") +
                                 $"\nor give the class a default: [Integration(\"{name}\", BaseUrl = \"https://api.example.com/\")]";
            }
            else if (!Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                yield return $"{path}:BaseUrl = \"{o.BaseUrl}\" is not an absolute http(s) URL.\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"{path}:BaseUrl", "https://api.example.com/");
            }
        }

        if (o.Timeout < TimeSpan.Zero)
            yield return $"{path}:Timeout is {o.Timeout}; it must be zero (no timeout) or longer.\n" +
                         FunctionalKitConfigurationMessages.SettingFix($"{path}:Timeout", "00:00:30");
        if (o.Retry.MaxRetries is < 0 or > 100)
            yield return $"{path}:Retry:MaxRetries is {o.Retry.MaxRetries}; use 0 (no retries) to 100.\n" +
                         FunctionalKitConfigurationMessages.SettingFix($"{path}:Retry:MaxRetries", "2");
        if (o.Retry.Delay < TimeSpan.Zero || o.Retry.Delay > TimeSpan.FromDays(1))
            yield return $"{path}:Retry:Delay is {o.Retry.Delay}; use zero to one day.\n" +
                         FunctionalKitConfigurationMessages.SettingFix($"{path}:Retry:Delay", "00:00:00.200");

        var cb = o.CircuitBreaker;
        if (cb.Enabled)
        {
            if (cb.FailureRatio is <= 0 or > 1)
                yield return $"{path}:CircuitBreaker:FailureRatio is {cb.FailureRatio}; it must be above 0 and at most 1.\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"{path}:CircuitBreaker:FailureRatio", "0.5");
            if (cb.MinimumThroughput < 2)
                yield return $"{path}:CircuitBreaker:MinimumThroughput is {cb.MinimumThroughput}; it must be at least 2.\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"{path}:CircuitBreaker:MinimumThroughput", "10");
            if (cb.SamplingDuration < TimeSpan.FromMilliseconds(500))
                yield return $"{path}:CircuitBreaker:SamplingDuration is {cb.SamplingDuration}; it must be at least 500 ms.\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"{path}:CircuitBreaker:SamplingDuration", "00:00:30");
            if (cb.BreakDuration < TimeSpan.FromMilliseconds(500))
                yield return $"{path}:CircuitBreaker:BreakDuration is {cb.BreakDuration}; it must be at least 500 ms.\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"{path}:CircuitBreaker:BreakDuration", "00:00:30");
        }

        var auth = o.Auth;
        var authPath = $"{path}:Auth";
        switch (auth.Type)
        {
            case IntegrationAuthType.ApiKey when string.IsNullOrEmpty(auth.Value):
                yield return Missing(name, "ApiKey", $"{authPath}:Value", "your-api-key");
                break;
            case IntegrationAuthType.Bearer when string.IsNullOrEmpty(auth.Token):
                yield return Missing(name, "Bearer", $"{authPath}:Token", "your-token");
                break;
            case IntegrationAuthType.Basic when string.IsNullOrEmpty(auth.Username):
                yield return Missing(name, "Basic", $"{authPath}:Username", "user");
                break;
            case IntegrationAuthType.OAuth2:
                if (string.IsNullOrEmpty(auth.TokenUrl))
                    yield return Missing(name, "OAuth2", $"{authPath}:TokenUrl", "https://auth.example.com/oauth/token");
                else if (!Uri.TryCreate(auth.TokenUrl, UriKind.Absolute, out _) && string.IsNullOrWhiteSpace(o.BaseUrl))
                    yield return $"{authPath}:TokenUrl = \"{auth.TokenUrl}\" is relative, but there is no BaseUrl to resolve it against.\n" +
                                 FunctionalKitConfigurationMessages.SettingFix($"{authPath}:TokenUrl", "https://auth.example.com/oauth/token");
                if (string.IsNullOrEmpty(auth.ClientId))
                    yield return Missing(name, "OAuth2", $"{authPath}:ClientId", "your-client-id");
                if (string.IsNullOrEmpty(auth.ClientSecret))
                    yield return Missing(name, "OAuth2", $"{authPath}:ClientSecret", "your-client-secret");
                break;
        }

        if (auth.Type != IntegrationAuthType.None && !isHttp)
            yield return $"{authPath}:Type is {auth.Type}, but \"{name}\" is not an HTTP integration, so the setting is not used.\n" +
                         "Fix: remove it, and authenticate in the integration's code (for example with the provider's SDK).";
    }

    private static string Missing(string name, string type, string path, string example) =>
        $"Integration \"{name}\" uses {type} auth but {path} is not set.\n" +
        FunctionalKitConfigurationMessages.SettingFix(path, example) +
        "\nKeep secrets out of appsettings.json: use dotnet user-secrets or an environment variable.";
}
