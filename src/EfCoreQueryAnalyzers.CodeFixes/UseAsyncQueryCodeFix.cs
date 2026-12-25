using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Simplification;

namespace EfCoreQueryAnalyzers;

/// <summary>
/// EFQ003 fix: <c>q.ToList()</c> → <c>await q.ToListAsync(cancellationToken)</c>. Passes the enclosing method's
/// CancellationToken when it has one, adds <c>using Microsoft.EntityFrameworkCore;</c> when the extension method
/// needs it, and parenthesises when the result is used further: <c>(await q.ToListAsync()).Count</c>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UseAsyncQueryCodeFix)), Shared]
public sealed class UseAsyncQueryCodeFix : CodeFixProvider
{
    private const string EfNamespace = "Microsoft.EntityFrameworkCore";

    public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create(Rules.SyncQueryInAsync.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var invocation = root?.FindNode(context.Span, getInnermostNodeForTie: true).AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault();
        if (invocation?.Expression is not MemberAccessExpressionSyntax member)
        {
            return;
        }

        var asyncName = member.Name.Identifier.ValueText + "Async";
        context.RegisterCodeFix(
            CodeAction.Create($"Use await {asyncName}", ct => FixAsync(context.Document, invocation, ct), equivalenceKey: nameof(UseAsyncQueryCodeFix)),
            context.Diagnostics);
    }

    private static async Task<Document> FixAsync(Document document, InvocationExpressionSyntax invocation, CancellationToken cancellationToken)
    {
        var root = (CompilationUnitSyntax)(await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
        var model = (await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false))!;
        var member = (MemberAccessExpressionSyntax)invocation.Expression;
        var method = model.GetSymbolInfo(invocation, cancellationToken).Symbol as IMethodSymbol;
        var name = member.Name.Identifier.ValueText;

        var arguments = invocation.ArgumentList;
        if (name != "Find" && CancellationTokenInScope(invocation, model, cancellationToken) is { } token)
        {
            arguments = arguments.AddArguments(SyntaxFactory.Argument(SyntaxFactory.IdentifierName(token)));
        }

        var asyncCall = SyntaxFactory.InvocationExpression(member.WithName(SyntaxFactory.IdentifierName(name + "Async")), arguments);
        ExpressionSyntax awaited = SyntaxFactory.AwaitExpression(asyncCall);
        if (invocation.Parent is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or ConditionalAccessExpressionSyntax)
        {
            awaited = SyntaxFactory.ParenthesizedExpression(awaited);
        }

        var newRoot = root.ReplaceNode(invocation, awaited.WithTriviaFrom(invocation).WithAdditionalAnnotations(Formatter.Annotation, Simplifier.Annotation));

        // Enumerable/Queryable → EntityFrameworkQueryableExtensions: the async operator is in another namespace.
        var isExtension = method?.IsExtensionMethod == true || method?.ReducedFrom is not null;
        if (isExtension && !newRoot.Usings.Any(u => u.Name?.ToString() == EfNamespace) && !InNamespace(invocation, EfNamespace))
        {
            newRoot = AddUsing(newRoot, EfNamespace);
        }

        return document.WithSyntaxRoot(newRoot);
    }

    /// <summary>Adds the directive where the IDE would: System directives first, then alphabetical.</summary>
    private static CompilationUnitSyntax AddUsing(CompilationUnitSyntax root, string name)
    {
        // Reuse the file's own line ending, so an LF file does not get a CRLF line.
        var fileNewLine = root.DescendantTrivia().FirstOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
        var newLine = fileNewLine.IsKind(SyntaxKind.EndOfLineTrivia) ? fileNewLine : SyntaxFactory.ElasticCarriageReturnLineFeed;
        var directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(name)).WithTrailingTrivia(newLine);
        var usings = root.Usings;
        var index = 0;
        while (index < usings.Count && SortsBefore(usings[index].Name?.ToString() ?? string.Empty, name))
        {
            index++;
        }

        if (index == 0 && usings.Count > 0)
        {
            // Taking the first position: the file's leading trivia (comments, headers) stays at the top.
            directive = directive.WithLeadingTrivia(usings[0].GetLeadingTrivia());
            usings = usings.Replace(usings[0], usings[0].WithLeadingTrivia());
        }

        return root.WithUsings(usings.Insert(index, directive));
    }

    private static bool SortsBefore(string existing, string name)
    {
        var existingIsSystem = existing == "System" || existing.StartsWith("System.", StringComparison.Ordinal);
        return existingIsSystem || string.CompareOrdinal(existing, name) < 0;
    }

    /// <summary>The name of a CancellationToken parameter of the nearest enclosing function, if any.</summary>
    private static string? CancellationTokenInScope(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
    {
        foreach (var function in node.Ancestors().Where(QueryFacts.IsFunction))
        {
            var symbol = model.GetSymbolInfo(function, cancellationToken).Symbol ?? model.GetDeclaredSymbol(function, cancellationToken);
            if (symbol is IMethodSymbol method)
            {
                var token = method.Parameters.FirstOrDefault(p => p.Type.ToDisplayString() == "System.Threading.CancellationToken");
                if (token is not null)
                {
                    return token.Name;
                }
            }

            if (function is not AnonymousFunctionExpressionSyntax)
            {
                break; // do not reach past a method into its containing type
            }
        }

        return null;
    }

    private static bool InNamespace(SyntaxNode node, string name) =>
        node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Any(n => n.Name.ToString().StartsWith(name, StringComparison.Ordinal));
}
