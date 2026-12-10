using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FunctionalKit.Hosting;

/// <summary>
/// Marks an assembly as a FunctionalKit module. <c>AddFunctionalKit()</c> finds modules on its own: installing the
/// package is enough, there is no extra call to make.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class FunctionalKitModuleAttribute(Type moduleType) : Attribute
{
    /// <summary>A class implementing <see cref="IFunctionalKitModule"/> with a public parameterless constructor.</summary>
    public Type ModuleType { get; } = moduleType;
}

/// <summary>
/// An optional package that <c>AddFunctionalKit()</c> sets up from conventions, such as FunctionalKit.MongoDB,
/// FunctionalKit.Queue.Kafka or FunctionalKit.Authentication. Each module usually stays off until it finds its
/// connection string or settings, so installing one changes nothing until it is configured.
/// </summary>
public interface IFunctionalKitModule
{
    /// <summary>Short name shown in the startup log, for example <c>mongodb</c>.</summary>
    string Name { get; }

    /// <summary>
    /// Section under <c>FunctionalKit</c> holding the module's settings (for example <c>MongoDB</c> for
    /// <c>FunctionalKit:MongoDB</c>), or null when it has none.
    /// </summary>
    string? SectionName { get; }

    /// <summary>Type the section binds to. Must have a public parameterless constructor.</summary>
    Type? OptionsType { get; }

    /// <summary>
    /// Checks the module's settings and connection strings before anything is registered. Each problem must say
    /// what is wrong and how to fix it; every module's problems are reported together.
    /// </summary>
    IEnumerable<string> Validate(FunctionalKitModuleContext context);

    /// <summary>
    /// Registers the module's services. Returns a short description for the startup log, such as
    /// <c>app @ localhost:27017</c>, or null when the module found nothing to set up.
    /// </summary>
    string? Register(FunctionalKitModuleContext context);
}

/// <summary>
/// What a module may read and add while <c>AddFunctionalKit()</c> runs.
/// </summary>
public sealed class FunctionalKitModuleContext
{
    internal FunctionalKitModuleContext(IServiceCollection services, IConfiguration configuration,
        string? applicationName, string? environmentName, FunctionalKitHostingOptions options)
    {
        Services = services;
        Configuration = configuration;
        ApplicationName = applicationName;
        EnvironmentName = environmentName;
        Options = options;
    }

    /// <summary>The application's services.</summary>
    public IServiceCollection Services { get; }

    /// <summary>The application's configuration.</summary>
    public IConfiguration Configuration { get; }

    /// <summary>The host's application name, when known.</summary>
    public string? ApplicationName { get; }

    /// <summary>The host's environment name, when known.</summary>
    public string? EnvironmentName { get; }

    /// <summary>True when the environment is Production.</summary>
    public bool IsProduction => string.Equals(EnvironmentName, "Production", StringComparison.OrdinalIgnoreCase);

    /// <summary>FunctionalKit's options, after configuration and the code delegate.</summary>
    public FunctionalKitHostingOptions Options { get; }

    /// <summary>
    /// The queue transport chosen so far: "off", "in-memory", "rabbitmq", or what a module set with
    /// <see cref="UseQueueTransport"/>.
    /// </summary>
    public string QueueTransport { get; private set; } = "off";

    internal List<HealthCheckRegistration> HealthChecks { get; } = [];
    internal List<string> TracingSources { get; } = [];
    internal List<string> MetricNames { get; } = [];
    internal List<string> Warnings { get; } = [];

    /// <summary>Records that the module replaced the queue transport, for the startup log.</summary>
    public void UseQueueTransport(string name) => QueueTransport = name;

    /// <summary>The module's options, as bound from its section and changed by the code delegate.</summary>
    public T GetOptions<T>() where T : class, new() => Options.Module<T>();

    /// <summary>
    /// Adds a health check tagged "ready" (and <paramref name="tags"/>), when health checks are on.
    /// </summary>
    public void AddHealthCheck(string name, Func<IServiceProvider, IHealthCheck> factory, params string[] tags) =>
        HealthChecks.Add(new HealthCheckRegistration(name, factory, failureStatus: null,
            tags: ["ready", .. tags], timeout: TimeSpan.FromSeconds(5)));

    /// <summary>Activity sources to trace when OpenTelemetry is on. Wildcards are allowed.</summary>
    public void AddTracingSources(params string[] sources) => TracingSources.AddRange(sources);

    /// <summary>Meters to collect when OpenTelemetry is on. Wildcards are allowed.</summary>
    public void AddMeters(params string[] meters) => MetricNames.AddRange(meters);

    /// <summary>Logs a warning at startup: the setup works but is probably not what is wanted.</summary>
    public void AddWarning(string warning) => Warnings.Add(warning);

    /// <summary>The first of <paramref name="names"/> under <c>ConnectionStrings</c> that has a value.</summary>
    public (string Name, string Value)? FindConnectionString(params IEnumerable<string> names) =>
        ConfigurationValidator.FindConnectionString(Configuration, names);
}

/// <summary>
/// Helpers for writing configuration problems in the same style as the rest of FunctionalKit.
/// </summary>
public static class FunctionalKitConfigurationMessages
{
    /// <summary>
    /// "Fix: set it in appsettings.json ... or as an environment variable ... No server running locally? docker run ..."
    /// </summary>
    public static string ConnectionStringFix(string name, string example, string? docker = null) =>
        "Fix: set it in appsettings.json (or appsettings.Development.json):\n" +
        $"  \"ConnectionStrings\": {{ \"{name}\": \"{example}\" }}\n" +
        $"or as an environment variable: ConnectionStrings__{name}={example}" +
        (docker is null ? "" : $"\nNo server running locally? {docker}");

    /// <summary>A setting written as JSON and as an environment variable, for example for <c>FunctionalKit:Jwt:Audience</c>.</summary>
    public static string SettingFix(string path, string example)
    {
        var segments = path.Split(':');
        var nested = $"\"{segments[^1]}\": {Json(example)}";
        for (var i = segments.Length - 2; i >= 0; i--)
            nested = $"\"{segments[i]}\": {{ {nested} }}";
        return $"Fix: set it in appsettings.json:\n  {nested}\nor as an environment variable: {path.Replace(":", "__")}={example}";
    }

    /// <summary>Replaces the password in a URI such as <c>mongodb://user:secret@host</c> with <c>***</c>.</summary>
    public static string RedactUri(string value)
    {
        var at = value.IndexOf('@');
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        if (at < 0 || scheme < 0 || at < scheme)
            return value;
        var userInfo = value[(scheme + 3)..at];
        var colon = userInfo.IndexOf(':');
        return colon < 0 ? value : value[..(scheme + 3)] + userInfo[..colon] + ":***" + value[at..];
    }

    private static string Json(string value) =>
        value is "true" or "false" || double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out _)
            ? value
            : $"\"{value}\"";
}

/// <summary>
/// Finds installed modules: assemblies already loaded, plus FunctionalKit's own module packages when they are
/// installed but not loaded yet (an assembly only loads once code touches it).
/// </summary>
internal static class ModuleCatalog
{
    /// <summary>FunctionalKit's module packages, with the section and connection strings each one reads.</summary>
    internal static readonly (string Package, string Section, string[] ConnectionStrings)[] Known =
    [
        ("FunctionalKit.MongoDB", "MongoDB", ["MongoDB", "Mongo"]),
        ("FunctionalKit.Queue.Kafka", "Kafka", ["Kafka"]),
        ("FunctionalKit.Authentication", "Jwt", []),
        ("FunctionalKit.Outbox", "Outbox", []),
        ("FunctionalKit.Integrations", "Integrations", [])
    ];

    private static readonly Lazy<IReadOnlyList<IFunctionalKitModule>> Installed = new(Discover);

    public static IReadOnlyList<IFunctionalKitModule> Modules => Installed.Value;

    private static IReadOnlyList<IFunctionalKitModule> Discover()
    {
        foreach (var (package, _, _) in Known)
        {
            if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == package))
                continue;
            try
            {
                Assembly.Load(new AssemblyName(package));
            }
            catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                // Not installed.
            }
        }

        var modules = new List<IFunctionalKitModule>();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic)
                continue;
            IEnumerable<FunctionalKitModuleAttribute> attributes;
            try
            {
                attributes = assembly.GetCustomAttributes<FunctionalKitModuleAttribute>();
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var attribute in attributes)
            {
                if (modules.Any(m => m.GetType() == attribute.ModuleType))
                    continue;
                if (Activator.CreateInstance(attribute.ModuleType) is IFunctionalKitModule module)
                    modules.Add(module);
            }
        }

        return modules.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Hints for connection strings or sections that belong to a module package that is not installed.
    /// </summary>
    public static IEnumerable<string> MissingPackageHints(IConfiguration configuration, IReadOnlyList<IFunctionalKitModule> modules)
    {
        foreach (var (package, section, names) in Known)
        {
            if (modules.Any(m => m.GetType().Assembly.GetName().Name == package))
                continue;
            var found = ConfigurationValidator.FindConnectionString(configuration, names);
            if (found is not null)
                yield return $"ConnectionStrings:{found.Value.Name} is set, but nothing uses it because the {package} " +
                             $"package is not installed. Run: dotnet add package {package}";
        }
    }

    /// <summary>The package that reads <c>FunctionalKit:{section}</c>, when it is one of FunctionalKit's own.</summary>
    public static string? PackageForSection(string section) =>
        Known.FirstOrDefault(k => string.Equals(k.Section, section, StringComparison.OrdinalIgnoreCase)).Package;
}
