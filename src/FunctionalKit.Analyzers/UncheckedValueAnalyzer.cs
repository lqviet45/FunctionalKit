using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace FunctionalKit.Analyzers;

/// <summary>
/// FK002: reading <c>.Value</c> (or <c>Result.Error</c>) without checking the state first. Those properties throw
/// InvalidOperationException in the other state.
/// </summary>
/// <remarks>
/// The check is deliberately forgiving: a read counts as checked when the same variable's state member
/// (IsSuccess, IsFailure, HasValue, IsEmpty, IsValid, IsInvalid) appears anywhere earlier in the same member,
/// whether in an if, a ternary, an early return or an assertion such as <c>Assert.True(result.IsSuccess)</c>.
/// It only flags reads with no check at all, which are the ones that blow up in production.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UncheckedValueAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Descriptors.UncheckedValue);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var types = FunctionalTypes.Create(start.Compilation);
            if (types is null)
                return;
            start.RegisterSyntaxNodeAction(c => Analyze(c, types), SyntaxKind.SimpleMemberAccessExpression);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, FunctionalTypes types)
    {
        var access = (MemberAccessExpressionSyntax)context.Node;
        var name = access.Name.Identifier.ValueText;
        if (name != "Value" && name != "Error")
            return;
        if (IsInsideNameOf(access))
            return;

        var model = context.SemanticModel;
        var token = context.CancellationToken;
        var kind = types.KindOf(model.GetTypeInfo(access.Expression, token).Type);
        if (kind is null || Array.IndexOf(kind.ThrowingMembers, name) < 0)
            return;
        if (model.GetSymbolInfo(access, token).Symbol is not IPropertySymbol)
            return;

        var receiver = model.GetSymbolInfo(access.Expression, token).Symbol;
        if (receiver is ILocalSymbol or IParameterSymbol or IFieldSymbol or IPropertySymbol &&
            IsChecked(access, receiver, kind, model, token))
            return;

        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.UncheckedValue,
            access.Name.GetLocation(),
            access.ToString(),
            kind.DisplayName,
            IsSimple(access.Expression) ? access.Expression + "." + kind.CheckMember : kind.CheckMember));
    }

    private static bool IsChecked(MemberAccessExpressionSyntax access, ISymbol receiver, FunctionalTypes.Kind kind,
        SemanticModel model, CancellationToken token)
    {
        var scope = Scope(access);
        foreach (var node in scope.DescendantNodes())
        {
            if (node.SpanStart >= access.SpanStart)
                break;

            switch (node)
            {
                // result.IsSuccess, !result.HasValue, Assert.True(result.IsValid) ...
                case MemberAccessExpressionSyntax guard
                    when Array.IndexOf(kind.GuardMembers, guard.Name.Identifier.ValueText) >= 0 &&
                         SameVariable(model.GetSymbolInfo(guard.Expression, token).Symbol, receiver):
                    return true;

                // result is { IsSuccess: true }
                case IsPatternExpressionSyntax pattern
                    when MentionsGuard(pattern.Pattern, kind) &&
                         SameVariable(model.GetSymbolInfo(pattern.Expression, token).Symbol, receiver):
                    return true;
            }
        }
        return false;
    }

    private static bool MentionsGuard(PatternSyntax pattern, FunctionalTypes.Kind kind)
    {
        foreach (var name in pattern.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (Array.IndexOf(kind.GuardMembers, name.Identifier.ValueText) >= 0)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Same symbol, or two lambda parameters with the same name, as in
    /// <c>results.Where(r =&gt; r.IsSuccess).Select(r =&gt; r.Value)</c>.
    /// </summary>
    private static bool SameVariable(ISymbol? candidate, ISymbol receiver)
    {
        if (candidate is null)
            return false;
        if (SymbolEqualityComparer.Default.Equals(candidate, receiver))
            return true;
        return candidate is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } } p1 &&
               receiver is IParameterSymbol { ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } } p2 &&
               p1.Name == p2.Name;
    }

    /// <summary>The whole member (method, property, constructor...) the read is in; the whole file for top-level statements.</summary>
    private static SyntaxNode Scope(SyntaxNode node)
    {
        var member = node.FirstAncestorOrSelf<MemberDeclarationSyntax>();
        return member is null or GlobalStatementSyntax ? node.SyntaxTree.GetRoot() : member;
    }

    private static bool IsSimple(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax or ThisExpressionSyntax => true,
        MemberAccessExpressionSyntax member => IsSimple(member.Expression),
        _ => false,
    };

    private static bool IsInsideNameOf(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(i =>
            i.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" });
}
