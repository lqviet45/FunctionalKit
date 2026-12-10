using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace FunctionalKit.Analyzers;

/// <summary>
/// FK003: <c>.Result</c>, <c>.Wait()</c> or <c>.GetAwaiter().GetResult()</c> on a Task&lt;Result&lt;T&gt;&gt;
/// (or a task of Optional, Validation, Either) instead of <c>await</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BlockingWaitAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Property telling the code fix which form was used: Result, Wait or GetResult.</summary>
    public const string FormKey = "Form";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.BlockingWait);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var types = FunctionalTypes.Create(start.Compilation);
            if (types is null || types.Task is null)
                return;
            start.RegisterSyntaxNodeAction(c => Analyze(c, types), SyntaxKind.SimpleMemberAccessExpression);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, FunctionalTypes types)
    {
        var access = (MemberAccessExpressionSyntax)context.Node;
        var model = context.SemanticModel;
        var token = context.CancellationToken;
        SyntaxNode reported;
        ExpressionSyntax task;
        string form;

        switch (access.Name.Identifier.ValueText)
        {
            case "Result":
                reported = access;
                task = access.Expression;
                form = "Result";
                break;

            case "Wait" when access.Parent is InvocationExpressionSyntax wait:
                reported = wait;
                task = access.Expression;
                form = "Wait";
                break;

            // task.GetAwaiter().GetResult()
            case "GetResult" when access.Parent is InvocationExpressionSyntax getResult &&
                                  access.Expression is InvocationExpressionSyntax
                                  {
                                      Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetAwaiter" } getAwaiter
                                  }:
                reported = getResult;
                task = getAwaiter.Expression;
                form = "GetResult";
                break;

            default:
                return;
        }

        var kind = types.KindOfTask(model.GetTypeInfo(task, token).Type);
        if (kind is null)
            return;
        // Make sure "Result" is the Task property, not a user property that happens to share the name.
        if (form == "Result" &&
            !(model.GetSymbolInfo(access, token).Symbol is IPropertySymbol property && types.IsTaskLike(property.ContainingType)))
            return;

        var properties = ImmutableDictionary<string, string?>.Empty.Add(FormKey, form);
        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.BlockingWait, reported.GetLocation(), properties,
            reported.ToString(), $"Task<{kind.DisplayName}>"));
    }
}
