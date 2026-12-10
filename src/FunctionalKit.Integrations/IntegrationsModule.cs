using System.Reflection;
using FunctionalKit.Hosting;
using FunctionalKit.Integrations;
using Microsoft.Extensions.Configuration;

[assembly: FunctionalKitModule(typeof(IntegrationsModule))]
[assembly: FunctionalKit.Configuration.FunctionalKitSettingsSection("Integrations", typeof(IntegrationsOptions))]

namespace FunctionalKit.Integrations;

/// <summary>
/// Installing FunctionalKit.Integrations is enough: <c>AddFunctionalKit()</c> registers every integration class in
/// the application and a ready-made <see cref="IHttpIntegration"/> for every other entry of
/// <c>FunctionalKit:Integrations</c>, and traces and measures their calls.
/// </summary>
public sealed class IntegrationsModule : IFunctionalKitModule
{
    /// <inheritdoc />
    public string Name => "integrations";

    /// <inheritdoc />
    public string? SectionName => "Integrations";

    /// <inheritdoc />
    public Type? OptionsType => typeof(IntegrationsOptions);

    /// <inheritdoc />
    public IEnumerable<string> Validate(FunctionalKitModuleContext context)
    {
        var types = IntegrationDiscovery.FindTypes();
        var byName = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in types)
        {
            var name = IntegrationNames.For(type);
            if (byName.TryGetValue(name, out var other))
                yield return $"Two integrations are named \"{name}\": {other.FullName} and {type.FullName}.\n" +
                             "Fix: give one of them another name with [Integration(\"OtherName\")].";
            else
                byName[name] = type;
        }

        var configured = context.GetOptions<IntegrationsOptions>();
        foreach (var (name, options) in configured)
        {
            byName.TryGetValue(name, out var type);
            var isHttp = type is null || IntegrationServiceCollectionExtensions.IsHttp(type);
            if (type is null && string.IsNullOrWhiteSpace(options.BaseUrl))
            {
                var hint = byName.Count == 0
                    ? ""
                    : $"\nIntegration classes found: {string.Join(", ", byName.Keys.Order(StringComparer.OrdinalIgnoreCase))}. Is \"{name}\" a typo of one of them?";
                yield return $"FunctionalKit:Integrations:{name} has no BaseUrl, and no integration class is named \"{name}\".\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"FunctionalKit:Integrations:{name}:BaseUrl", "https://api.example.com/") +
                             hint;
                continue;
            }

            // A missing base URL of a class is checked at startup, once code settings have run too.
            foreach (var problem in IntegrationOptionsChecks.Check(name, options, isHttp, requireBaseUrl: false))
                yield return problem;
        }
    }

    /// <inheritdoc />
    public string? Register(FunctionalKitModuleContext context)
    {
        context.Services.AddFunctionalKitIntegrations(context.Configuration, IntegrationDiscovery.FindTypes());
        context.AddTracingSources(IntegrationTelemetry.Name);
        context.AddMeters(IntegrationTelemetry.Name);
        var names = IntegrationServiceCollectionExtensions.RegisteredNames(context.Services);
        return names.Count == 0 ? null : string.Join(", ", names);
    }
}

/// <summary>Finds integration classes and configured integration names.</summary>
internal static class IntegrationDiscovery
{
    private const string PackageName = "FunctionalKit.Integrations";

    private static readonly string[] FrameworkPrefixes =
        ["System", "Microsoft", "netstandard", "mscorlib", "WindowsBase", "xunit", "testhost", "NuGet", "Polly", "OpenTelemetry"];

    /// <summary>Integration classes in the application's assemblies that reference FunctionalKit.Integrations.</summary>
    public static IReadOnlyList<Type> FindTypes() => FindTypes(ApplicationAssemblies());

    public static IReadOnlyList<Type> FindTypes(IEnumerable<Assembly> assemblies) =>
        assemblies.Distinct()
            .SelectMany(LoadableTypes)
            .Where(t => t is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } &&
                        typeof(IntegrationBase).IsAssignableFrom(t) &&
                        !t.IsDefined(typeof(SkipIntegrationDiscoveryAttribute), false) &&
                        t.Assembly.GetName().Name != PackageName)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToList();

    /// <summary>The entries under <c>FunctionalKit:Integrations</c>.</summary>
    public static IEnumerable<string> ConfiguredNames(IConfiguration configuration) =>
        configuration.GetSection(IntegrationNames.Section).GetChildren().Select(c => c.Key);

    /// <summary>
    /// The entry assembly, the assemblies it references (loading them if needed) and any other loaded assembly,
    /// keeping those that reference FunctionalKit.Integrations.
    /// </summary>
    private static IEnumerable<Assembly> ApplicationAssemblies()
    {
        var seen = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Assembly>();

        void Visit(Assembly assembly)
        {
            if (assembly.IsDynamic || assembly.GetName().Name is not { } name || IsFramework(name) || !seen.TryAdd(name, assembly))
                return;
            queue.Enqueue(assembly);
        }

        if (Assembly.GetEntryAssembly() is { } entry)
            Visit(entry);
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
            Visit(loaded);

        while (queue.TryDequeue(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is null || IsFramework(reference.Name) || seen.ContainsKey(reference.Name))
                    continue;
                try
                {
                    Visit(Assembly.Load(reference));
                }
                catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    // Not available at run time.
                }
            }
        }

        return seen.Values.Where(a => a.GetReferencedAssemblies().Any(r => r.Name == PackageName));
    }

    private static bool IsFramework(string name) =>
        FrameworkPrefixes.Any(p => name.Equals(p, StringComparison.OrdinalIgnoreCase) ||
                                   name.StartsWith(p + ".", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null)!;
        }
    }
}
