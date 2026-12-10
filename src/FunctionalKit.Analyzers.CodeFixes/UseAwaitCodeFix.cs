using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Simplification;

namespace FunctionalKit.Analyzers;

/// <summary>FK003 quick fix: replace <c>.Result</c>, <c>.Wait()</c> or <c>.GetAwaiter().GetResult()</c> with <c>await</c>.</summary>
/// <remarks>Offered only inside an async method, local function or lambda, where await is allowed as is.</remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseAwaitCodeFix)), Shared]
public sealed class UseAwaitCodeFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(Descriptors.BlockingWaitId);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
            return;

        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(BlockingWaitAnalyzer.FormKey, out var form))
                continue;
            var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            var target = form == "Result"
                ? node.FirstAncestorOrSelf<MemberAccessExpressionSyntax>() as ExpressionSyntax
                : node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
            if (target is null || !IsInAsyncFunction(target))
                continue;
            var task = Task(target, form);
            if (task is null)
                continue;

            ExpressionSyntax awaited = SyntaxFactory.AwaitExpression(task.WithoutTrivia());
            if (form != "Wait")
                awaited = SyntaxFactory.ParenthesizedExpression(awaited).WithAdditionalAnnotations(Simplifier.Annotation);
            awaited = awaited.WithTriviaFrom(target);

            context.RegisterCodeFix(
                CodeAction.Create(
                    "Use await",
                    _ => System.Threading.Tasks.Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(target, awaited))),
                    equivalenceKey: nameof(UseAwaitCodeFix)),
                diagnostic);
        }
    }

    private static ExpressionSyntax? Task(ExpressionSyntax target, string? form) => form switch
    {
        "Result" => ((MemberAccessExpressionSyntax)target).Expression,
        "Wait" => (((InvocationExpressionSyntax)target).Expression as MemberAccessExpressionSyntax)?.Expression,
        "GetResult" => ((((InvocationExpressionSyntax)target).Expression as MemberAccessExpressionSyntax)?.Expression
            as InvocationExpressionSyntax)?.Expression is MemberAccessExpressionSyntax getAwaiter
            ? getAwaiter.Expression
            : null,
        _ => null,
    };

    private static bool IsInAsyncFunction(SyntaxNode node)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax lambda:
                    return lambda.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword);
                case LocalFunctionStatementSyntax local:
                    return local.Modifiers.Any(SyntaxKind.AsyncKeyword);
                case MethodDeclarationSyntax method:
                    return method.Modifiers.Any(SyntaxKind.AsyncKeyword);
                case MemberDeclarationSyntax and not GlobalStatementSyntax:
                    return false;
                case CompilationUnitSyntax:
                    return true; // top-level statements may await
            }
        }
        return false;
    }
}
