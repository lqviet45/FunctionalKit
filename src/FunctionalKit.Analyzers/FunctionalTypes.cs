using Microsoft.CodeAnalysis;

namespace FunctionalKit.Analyzers;

/// <summary>The FunctionalKit types the analyzers know about, looked up once per compilation.</summary>
internal sealed class FunctionalTypes
{
    /// <summary>A FunctionalKit outcome type and the members that say which state it is in.</summary>
    internal sealed class Kind
    {
        public Kind(INamedTypeSymbol type, string displayName, string checkMember, string[] guardMembers, string[] throwingMembers)
        {
            Type = type;
            DisplayName = displayName;
            CheckMember = checkMember;
            GuardMembers = guardMembers;
            ThrowingMembers = throwingMembers;
        }

        public INamedTypeSymbol Type { get; }
        public string DisplayName { get; }
        public string CheckMember { get; }
        public string[] GuardMembers { get; }
        public string[] ThrowingMembers { get; }
    }

    private readonly List<Kind> _kinds = new();

    public INamedTypeSymbol? Task { get; }
    public INamedTypeSymbol? ValueTask { get; }
    public INamedTypeSymbol? NonGenericTask { get; }
    public INamedTypeSymbol? NonGenericValueTask { get; }

    private FunctionalTypes(Compilation compilation)
    {
        Add(compilation, "FunctionalKit.Core.Result`2", "Result", "IsSuccess", new[] { "IsSuccess", "IsFailure" }, new[] { "Value", "Error" });
        Add(compilation, "FunctionalKit.Core.Result`1", "Result", "IsSuccess", new[] { "IsSuccess", "IsFailure" }, new[] { "Value", "Error" });
        Add(compilation, "FunctionalKit.Core.Optional`1", "Optional", "HasValue", new[] { "HasValue", "IsEmpty" }, new[] { "Value" });
        Add(compilation, "FunctionalKit.Core.Validation`2", "Validation", "IsValid", new[] { "IsValid", "IsInvalid" }, new[] { "Value" });
        Add(compilation, "FunctionalKit.Core.Validation`1", "Validation", "IsValid", new[] { "IsValid", "IsInvalid" }, new[] { "Value" });
        Add(compilation, "FunctionalKit.Core.Either`2", "Either", "IsRight", new[] { "IsRight", "IsLeft" }, Array.Empty<string>());

        Task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
        ValueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
        NonGenericTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
        NonGenericValueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
    }

    /// <summary>Null when the compilation does not reference FunctionalKit, so the analyzer can stop early.</summary>
    public static FunctionalTypes? Create(Compilation compilation)
    {
        var types = new FunctionalTypes(compilation);
        return types._kinds.Count == 0 ? null : types;
    }

    private void Add(Compilation compilation, string metadataName, string display, string check, string[] guards, string[] throwing)
    {
        var type = compilation.GetTypeByMetadataName(metadataName);
        if (type is not null)
            _kinds.Add(new Kind(type, display, check, guards, throwing));
    }

    /// <summary>The kind of <paramref name="type"/> when it is a FunctionalKit outcome type.</summary>
    public Kind? KindOf(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named)
            return null;
        var definition = named.OriginalDefinition;
        foreach (var kind in _kinds)
        {
            if (SymbolEqualityComparer.Default.Equals(definition, kind.Type))
                return kind;
        }
        return null;
    }

    /// <summary>The kind wrapped by Task&lt;T&gt; or ValueTask&lt;T&gt;, such as Task&lt;Result&lt;User&gt;&gt;.</summary>
    public Kind? KindOfTask(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol { IsGenericType: true, TypeArguments.Length: 1 } named)
            return null;
        var definition = named.OriginalDefinition;
        if (!SymbolEqualityComparer.Default.Equals(definition, Task) &&
            !SymbolEqualityComparer.Default.Equals(definition, ValueTask))
            return null;
        return KindOf(named.TypeArguments[0]);
    }

    /// <summary>True for Task, ValueTask and their generic forms.</summary>
    public bool IsTaskLike(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named)
            return false;
        var definition = named.OriginalDefinition;
        return SymbolEqualityComparer.Default.Equals(definition, Task) ||
               SymbolEqualityComparer.Default.Equals(definition, ValueTask) ||
               SymbolEqualityComparer.Default.Equals(definition, NonGenericTask) ||
               SymbolEqualityComparer.Default.Equals(definition, NonGenericValueTask);
    }
}
