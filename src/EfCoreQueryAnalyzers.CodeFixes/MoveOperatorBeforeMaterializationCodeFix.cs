using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EfCoreQueryAnalyzers;

/// <summary>
/// EFQ002 fix. Composing operators move before ToList: <c>q.ToList().Where(p)</c> → <c>q.Where(p).ToList()</c>.
/// Reducing operators replace it: <c>q.ToList().Count()</c> → <c>q.Count()</c>, and <c>q.ToList().Count</c> → <c>q.Count()</c>.
/// Awaited ToListAsync is reported but not fixed: the right async rewrite depends on the operator.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MoveOperatorBeforeMaterializationCodeFix)), Shared]
public sealed class MoveOperatorBeforeMaterializationCodeFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(Rules.FilterAfterMaterialization.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var node = root?.FindNode(context.Span, getInnermostNodeForTie: true);
        var outer = node?.AncestorsAndSelf().FirstOrDefault(n => n is InvocationExpressionSyntax or MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Count" or "Length" } && Rewrite(n) is not null);
        if (root is null || outer is null)
        {
            return;
        }

        var name = outer is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } ? m.Name.Identifier.ValueText : "Count";
        var movesLambda = outer is InvocationExpressionSyntax call && call.ArgumentList.DescendantNodes().OfType<AnonymousFunctionExpressionSyntax>().Any();
        context.RegisterCodeFix(
            CodeAction.Create(
                Title(name, movesLambda),
                _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(outer, Rewrite(outer)!))),
                equivalenceKey: nameof(MoveOperatorBeforeMaterializationCodeFix)),
            context.Diagnostics);
    }

    /// <summary>
    /// The light-bulb text. When a lambda moves into the query, the title itself says the risk: EF Core then has to
    /// translate it to SQL, and a method it cannot translate throws at runtime instead of running in memory.
    /// </summary>
    internal static string Title(string operatorName, bool movesLambda) => movesLambda
        ? $"Apply '{operatorName}' in the database (throws at runtime if EF Core cannot translate the lambda to SQL)"
        : $"Apply '{operatorName}' in the database";

    /// <summary>
    /// The rewritten expression, or null when the shape is not one this fix understands. The original "." before
    /// ToList is reused, so a chain written one call per line keeps its line breaks and indentation.
    /// </summary>
    internal static ExpressionSyntax? Rewrite(SyntaxNode outer)
    {
        switch (outer)
        {
            // q.ToList().Op(args)
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax inner } op } invocation
                when Materializer(inner) is { } materializer:
                {
                    var applied = SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, materializer.Query, materializer.Dot, op.Name.WithoutTrivia()),
                        invocation.ArgumentList.WithoutTrailingTrivia());

                    ExpressionSyntax result = FilterAfterMaterializationAnalyzer.Composing.Contains(op.Name.Identifier.ValueText)
                        ? SyntaxFactory.InvocationExpression(
                            SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, applied, materializer.Name.WithoutTrivia()),
                            SyntaxFactory.ArgumentList())
                        : applied;

                    return result.WithLeadingTrivia(invocation.GetLeadingTrivia()).WithTrailingTrivia(invocation.GetTrailingTrivia());
                }

            // q.ToList().Count  /  q.ToArray().Length
            case MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax inner, Name.Identifier.ValueText: "Count" or "Length" } property
                when Materializer(inner) is { } materializer && property.Parent is not InvocationExpressionSyntax:
                return SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, materializer.Query, materializer.Dot, SyntaxFactory.IdentifierName("Count")),
                        SyntaxFactory.ArgumentList())
                    .WithLeadingTrivia(property.GetLeadingTrivia())
                    .WithTrailingTrivia(property.GetTrailingTrivia());

            default:
                return null;
        }
    }

    private static (ExpressionSyntax Query, SyntaxToken Dot, SimpleNameSyntax Name)? Materializer(InvocationExpressionSyntax inner) =>
        inner is { Expression: MemberAccessExpressionSyntax member, ArgumentList.Arguments.Count: 0 } && member.Name.Identifier.ValueText is "ToList" or "ToArray"
            ? (member.Expression, member.OperatorToken, member.Name)
            : null;
}
