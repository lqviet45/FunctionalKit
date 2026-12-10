using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace FunctionalKit.Analyzers.Tests;

/// <summary>Compiles a snippet against the real FunctionalKit assemblies and runs one analyzer (and code fix) on it.</summary>
internal static class AnalyzerHarness
{
    private const string Usings = """
        using System;
        using System.Linq;
        using System.Threading.Tasks;
        using FunctionalKit.Core;
        using FunctionalKit.Extensions;

        """;

    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
        .ToImmutableArray();

    public sealed record Found(string Id, string Text, int Line, string Message);

    public static Task<IReadOnlyList<Found>> Diagnose(DiagnosticAnalyzer analyzer, string source,
        params (string Path, string Content)[] additionalFiles) =>
        Diagnose(analyzer, source, References, additionalFiles);

    /// <summary>Like <see cref="Diagnose(DiagnosticAnalyzer, string, (string, string)[])"/>, for a project without FunctionalKit.Hosting.</summary>
    public static Task<IReadOnlyList<Found>> DiagnoseWithoutHosting(DiagnosticAnalyzer analyzer, string source,
        params (string Path, string Content)[] additionalFiles) =>
        Diagnose(analyzer, source,
            References.Where(r => !Path.GetFileName(r.Display ?? "").StartsWith("FunctionalKit.Hosting", StringComparison.Ordinal)).ToImmutableArray(),
            additionalFiles);

    private static async Task<IReadOnlyList<Found>> Diagnose(DiagnosticAnalyzer analyzer, string source,
        ImmutableArray<MetadataReference> references, (string Path, string Content)[] additionalFiles)
    {
        var code = Usings + source;
        var compilation = CSharpCompilation.Create(
            "Snippet",
            [CSharpSyntaxTree.ParseText(code, path: "Snippet.cs")],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, "Snippet does not compile:\n" + string.Join("\n", errors));

        var files = additionalFiles.Select(f => (AdditionalText)new InMemoryFile(f.Path, f.Content)).ToImmutableArray();
        var diagnostics = await compilation
            .WithAnalyzers([analyzer], new AnalyzerOptions(files))
            .GetAnalyzerDiagnosticsAsync();

        var usingLines = Usings.Count(c => c == '\n');
        return diagnostics
            .OrderBy(d => d.Location.SourceSpan.Start)
            .Select(d =>
            {
                var span = d.Location.GetLineSpan();
                var text = d.Location.IsInSource
                    ? code.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)
                    : files.Single(f => f.Path == span.Path).GetText()!.ToString(d.Location.SourceSpan);
                var line = d.Location.IsInSource ? span.StartLinePosition.Line + 1 - usingLines : span.StartLinePosition.Line + 1;
                return new Found(d.Id, text, line, d.GetMessage());
            })
            .ToList();
    }

    /// <summary>Applies the first fix offered for the first diagnostic and returns the snippet without the usings header.</summary>
    public static async Task<string> Fix(DiagnosticAnalyzer analyzer, CodeFixProvider fix, string source)
    {
        using var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("Snippet", LanguageNames.CSharp)
            .WithMetadataReferences(References)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var document = project.AddDocument("Snippet.cs", Usings + source);

        var compilation = (await document.Project.GetCompilationAsync())!;
        var diagnostic = (await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync())
            .OrderBy(d => d.Location.SourceSpan.Start)
            .First();

        var actions = new List<CodeAction>();
        await fix.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (a, _) => actions.Add(a), CancellationToken.None));
        if (actions.Count == 0)
            return source;

        var operations = await actions[0].GetOperationsAsync(CancellationToken.None);
        var changed = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetDocument(document.Id)!;
        changed = await Microsoft.CodeAnalysis.Simplification.Simplifier.ReduceAsync(changed,
            Microsoft.CodeAnalysis.Simplification.Simplifier.Annotation);
        var text = (await changed.GetTextAsync()).ToString();
        return text[Usings.Length..];
    }

    private sealed class InMemoryFile(string path, string content) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(content);
    }
}
