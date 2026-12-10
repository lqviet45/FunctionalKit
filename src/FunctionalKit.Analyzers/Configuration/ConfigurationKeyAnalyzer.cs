using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace FunctionalKit.Analyzers.Configuration;

/// <summary>
/// FK004: a key in the <c>FunctionalKit</c> section of appsettings*.json that AddFunctionalKit() does not read.
/// </summary>
/// <remarks>
/// Runs only when the project references FunctionalKit.Hosting. The allowed keys come from
/// FunctionalKitHostingOptions in that reference, plus the sections that module packages declare with
/// <c>[assembly: FunctionalKitSettingsSection("Name", typeof(TheirOptions))]</c>, so the list never goes stale.
/// The FunctionalKit package adds appsettings*.json to the analyzer's AdditionalFiles; set
/// <c>FunctionalKitAnalyzeAppSettings</c> to false in the project to turn that off.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConfigurationKeyAnalyzer : DiagnosticAnalyzer
{
    public const string SectionName = "FunctionalKit";
    private const string OptionsTypeName = "FunctionalKit.Hosting.FunctionalKitHostingOptions";
    private const string SectionAttributeName = "FunctionalKit.Configuration.FunctionalKitSettingsSectionAttribute";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.UnknownConfigurationKey);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationAction(compilation =>
        {
            var settingsFiles = compilation.Options.AdditionalFiles.Where(IsAppSettings).ToList();
            if (settingsFiles.Count == 0)
                return;
            var optionsType = compilation.Compilation.GetTypeByMetadataName(OptionsTypeName);
            if (optionsType is null)
                return;
            var schema = BuildSchema(optionsType, compilation.Compilation);
            if (schema is null)
                return;
            foreach (var file in settingsFiles)
                Check(compilation, file, schema);
        });
    }

    internal static bool IsAppSettings(AdditionalText file)
    {
        var name = Path.GetFileName(file.Path);
        return name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) &&
               name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    }

    private static SettingsSchema? BuildSchema(INamedTypeSymbol optionsType, Compilation compilation)
    {
        var schema = SettingsSchema.From(optionsType, compilation);
        if (schema is null)
            return null;

        var assemblies = new List<IAssemblySymbol> { compilation.Assembly };
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly)
                assemblies.Add(assembly);
        }

        foreach (var assembly in assemblies)
        {
            foreach (var attribute in assembly.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != SectionAttributeName ||
                    attribute.ConstructorArguments.Length != 2 ||
                    attribute.ConstructorArguments[0].Value is not string name ||
                    attribute.ConstructorArguments[1].Value is not ITypeSymbol type)
                    continue;
                schema.AddSection(name, SettingsSchema.From(type, compilation) ?? SettingsSchema.Open);
            }
        }
        return schema;
    }

    private static void Check(CompilationAnalysisContext context, AdditionalText file, SettingsSchema schema)
    {
        var text = file.GetText(context.CancellationToken);
        if (text is null)
            return;
        if (JsonReader.Parse(text.ToString()) is not JsonObject root)
            return;

        foreach (var property in root.Properties)
        {
            if (string.Equals(property.Name, SectionName, StringComparison.OrdinalIgnoreCase) &&
                property.Value is JsonObject section)
                CheckSection(context, file, text, section, schema, SectionName);
        }
    }

    private static void CheckSection(CompilationAnalysisContext context, AdditionalText file, SourceText text,
        JsonObject section, SettingsSchema schema, string path)
    {
        if (schema.IsOpen)
            return;

        foreach (var property in section.Properties)
        {
            var childPath = path + ":" + property.Name;
            if (!schema.Keys.TryGetValue(property.Name, out var child))
            {
                var location = Location.Create(file.Path, property.NameSpan, text.Lines.GetLinePositionSpan(property.NameSpan));
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.UnknownConfigurationKey, location, childPath, Hint(property.Name, path, schema)));
                continue;
            }
            if (child is not null && property.Value is JsonObject nested)
                CheckSection(context, file, text, nested, child, childPath);
        }
    }

    /// <summary>". Did you mean X? Settings allowed in Y: ..." with the closest key when one is close enough.</summary>
    private static string Hint(string key, string parent, SettingsSchema schema)
    {
        string? closest = null;
        var best = int.MaxValue;
        var limit = Math.Max(2, key.Length / 3);
        foreach (var candidate in schema.Keys.Keys)
        {
            var distance = Distance(key.ToLowerInvariant(), candidate.ToLowerInvariant());
            if (distance <= limit && distance < best)
            {
                best = distance;
                closest = candidate;
            }
        }

        var hint = closest is null ? "." : $". Did you mean {parent}:{closest}?";
        return hint + $" Settings allowed in {parent}: {string.Join(", ", schema.Keys.Keys)}";
    }

    private static int Distance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
            previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
