namespace FunctionalKit.Configuration;

/// <summary>
/// Declares that a package reads a section under <c>FunctionalKit</c> in appsettings.json, such as
/// <c>FunctionalKit:MongoDB</c>, bound to <paramref name="optionsType"/>. The FunctionalKit analyzer (FK004) uses it
/// to accept those keys and to check the keys inside the section at build time.
/// </summary>
/// <example><code>[assembly: FunctionalKitSettingsSection("MongoDB", typeof(MongoDbOptions))]</code></example>
/// <param name="name">The section name under <c>FunctionalKit</c>.</param>
/// <param name="optionsType">The class the section binds to.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class FunctionalKitSettingsSectionAttribute(string name, Type optionsType) : Attribute
{
    /// <summary>The section name under <c>FunctionalKit</c>.</summary>
    public string Name { get; } = name;

    /// <summary>The class the section binds to.</summary>
    public Type OptionsType { get; } = optionsType;
}
