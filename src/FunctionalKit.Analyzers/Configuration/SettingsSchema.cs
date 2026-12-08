using Microsoft.CodeAnalysis;

namespace FunctionalKit.Analyzers.Configuration;

/// <summary>
/// The keys a configuration section accepts, read from the options classes in the compilation's references, the
/// same way AddFunctionalKit() checks them at startup: public instance properties that are settable, or that
/// are sections of their own. Matching is case-insensitive, like the configuration binder.
/// </summary>
internal sealed class SettingsSchema
{
    private const int MaxDepth = 8;

    private SettingsSchema(bool isOpen)
    {
        IsOpen = isOpen;
    }

    /// <summary>A dictionary or list: any key is fine below it.</summary>
    public bool IsOpen { get; }

    /// <summary>Allowed keys, with null for single values and a schema for sections. Names keep their declared casing.</summary>
    public Dictionary<string, SettingsSchema?> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static SettingsSchema Open { get; } = new(isOpen: true);

    public static SettingsSchema? From(ITypeSymbol type, Compilation compilation) => Build(type, compilation, 0);

    /// <summary>Adds a section read by another package (a FunctionalKit module).</summary>
    public void AddSection(string name, SettingsSchema schema)
    {
        if (!Keys.ContainsKey(name))
            Keys[name] = schema;
    }

    private static SettingsSchema? Build(ITypeSymbol type, Compilation compilation, int depth)
    {
        if (IsScalar(type))
            return null;
        if (depth > MaxDepth || IsCollection(type, compilation))
            return Open;

        var schema = new SettingsSchema(isOpen: false);
        for (var current = type; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is not IPropertySymbol { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public } property)
                    continue;
                if (schema.Keys.ContainsKey(property.Name))
                    continue;
                var scalar = IsScalar(property.Type);
                var settable = property.SetMethod is { DeclaredAccessibility: Accessibility.Public };
                if (!settable && scalar)
                    continue;
                schema.Keys[property.Name] = scalar ? null : Build(property.Type, compilation, depth + 1);
            }
        }
        return schema;
    }

    private static bool IsScalar(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            type = nullable.TypeArguments[0];
        if (type.TypeKind == TypeKind.Enum)
            return true;
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean:
            case SpecialType.System_Char:
            case SpecialType.System_SByte:
            case SpecialType.System_Byte:
            case SpecialType.System_Int16:
            case SpecialType.System_UInt16:
            case SpecialType.System_Int32:
            case SpecialType.System_UInt32:
            case SpecialType.System_Int64:
            case SpecialType.System_UInt64:
            case SpecialType.System_Single:
            case SpecialType.System_Double:
            case SpecialType.System_Decimal:
            case SpecialType.System_String:
            case SpecialType.System_DateTime:
            case SpecialType.System_IntPtr:
            case SpecialType.System_UIntPtr:
                return true;
        }
        var name = type.ToDisplayString();
        return name is "System.TimeSpan" or "System.Uri" or "System.Guid" or "System.DateTimeOffset";
    }

    private static bool IsCollection(ITypeSymbol type, Compilation compilation)
    {
        if (type is IArrayTypeSymbol)
            return true;
        var enumerable = compilation.GetSpecialType(SpecialType.System_Collections_IEnumerable);
        return type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, enumerable)) ||
               SymbolEqualityComparer.Default.Equals(type, enumerable);
    }
}
