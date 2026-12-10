using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace FunctionalKit.Analyzers;

/// <summary>
/// FK001: a call returns a Result, Optional, Validation or Either (or a task of one) and the statement throws it away.
/// </summary>
/// <remarks>
/// Methods that take a callback returning nothing (Match with actions, Tap, OnSuccess, IfPresent, TapAsync...) exist
/// for their side effect and hand the same value back for chaining, so ignoring what they return is fine.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class IgnoredResultAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.IgnoredResult);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var types = FunctionalTypes.Create(start.Compilation);
            if (types is null)
                return;
            start.RegisterSyntaxNodeAction(c => Analyze(c, types), SyntaxKind.ExpressionStatement);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, FunctionalTypes types)
    {
        var statement = (ExpressionStatementSyntax)context.Node;
        var expression = statement.Expression;
        var awaited = false;
        if (expression is AwaitExpressionSyntax awaitExpression)
        {
            expression = awaitExpression.Expression;
            awaited = true;
        }

        // ConfigureAwait(false) wraps the call that matters.
        if (expression is InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait", Expression: InvocationExpressionSyntax inner }
            })
            expression = inner;

        if (expression is not InvocationExpressionSyntax invocation)
            return;
        if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol method)
            return;

        var returnType = method.ReturnType;
        var kind = types.KindOf(returnType);
        var description = kind?.DisplayName;
        if (kind is null && types.KindOfTask(returnType) is { } taskKind)
        {
            kind = taskKind;
            description = awaited ? taskKind.DisplayName : $"Task<{taskKind.DisplayName}>";
        }
        if (kind is null || IsSideEffectMethod(method, types))
            return;

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.IgnoredResult, invocation.GetLocation(), description, method.Name));
    }

    /// <summary>A method that takes a callback returning void, Task or ValueTask runs it for its side effect.</summary>
    private static bool IsSideEffectMethod(IMethodSymbol method, FunctionalTypes types)
    {
        foreach (var parameter in method.Parameters)
        {
            if (parameter.Type is INamedTypeSymbol { TypeKind: TypeKind.Delegate, DelegateInvokeMethod: { } invoke })
            {
                var result = invoke.ReturnType;
                if (invoke.ReturnsVoid ||
                    SymbolEqualityComparer.Default.Equals(result.OriginalDefinition, types.NonGenericTask) ||
                    SymbolEqualityComparer.Default.Equals(result.OriginalDefinition, types.NonGenericValueTask))
                    return true;
            }
        }
        return false;
    }
}
