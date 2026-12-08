using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace FunctionalKit.Analyzers;

/// <summary>FK001 quick fix: say on purpose that the result is not needed, with <c>_ = ...</c>.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DiscardResultCodeFix)), Shared]
public sealed class DiscardResultCodeFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(Descriptors.IgnoredResultId);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var statement = root?.FindNode(context.Span).FirstAncestorOrSelf<ExpressionStatementSyntax>();
        if (root is null || statement is null)
            return;

        context.RegisterCodeFix(
            CodeAction.Create(
                "Discard the result explicitly (_ = ...)",
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(statement, Discard(statement)))),
                equivalenceKey: nameof(DiscardResultCodeFix)),
            context.Diagnostics);
    }

    private static ExpressionStatementSyntax Discard(ExpressionStatementSyntax statement)
    {
        var expression = statement.Expression;
        var assignment = SyntaxFactory.AssignmentExpression(
                SyntaxKind.SimpleAssignmentExpression,
                SyntaxFactory.IdentifierName("_"),
                expression.WithoutLeadingTrivia())
            .WithLeadingTrivia(expression.GetLeadingTrivia());
        return statement.WithExpression(assignment);
    }
}
