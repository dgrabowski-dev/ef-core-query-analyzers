using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace EfCoreQueryAnalyzers;

/// <summary>EFQ001: a query executed once per iteration of a loop, or once per element in Select, ForEach and similar.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class QueryInLoopAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableHashSet<string> PerElementMethods = ImmutableHashSet.Create(
        "Select", "SelectMany", "Where", "Any", "All", "Count", "Sum", "First", "FirstOrDefault", "ToDictionary", "ToLookup", "GroupBy", "OrderBy", "ForEach");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.QueryInLoop);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (QueryFacts.Create(start.Compilation) is not { } facts)
            {
                return;
            }

            start.RegisterOperationAction(c => AnalyzeInvocation(c, facts), OperationKind.Invocation);
            start.RegisterOperationAction(c => AnalyzeForEach(c, facts), OperationKind.Loop);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, QueryFacts facts)
    {
        var invocation = (IInvocationOperation)context.Operation;
        if (!facts.ExecutesQuery(invocation) || EnclosingRepetition(invocation.Syntax, invocation.SemanticModel!, facts, context.CancellationToken) is not { } repetition)
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rules.QueryInLoop, QueryFacts.NameLocation(invocation.Syntax), invocation.TargetMethod.Name, repetition));
    }

    /// <summary>"foreach (var o in db.Orders.Where(…))" nested inside another loop also queries once per outer iteration.</summary>
    private static void AnalyzeForEach(OperationAnalysisContext context, QueryFacts facts)
    {
        if (context.Operation is not IForEachLoopOperation loop || !facts.IsDatabaseQuery(QueryFacts.Unwrap(loop.Collection)))
        {
            return;
        }

        if (EnclosingRepetition(loop.Syntax, loop.SemanticModel!, facts, context.CancellationToken) is { } repetition)
        {
            var collection = ((CommonForEachStatementSyntax)loop.Syntax).Expression;
            context.ReportDiagnostic(Diagnostic.Create(Rules.QueryInLoop, collection.GetLocation(), "foreach", repetition));
        }
    }

    /// <summary>The loop or per-element call that runs this node repeatedly, described for the message; null if none.</summary>
    internal static string? EnclosingRepetition(SyntaxNode node, SemanticModel model, QueryFacts facts, CancellationToken cancellationToken)
    {
        var child = node;
        for (var parent = node.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            switch (parent)
            {
                case ForEachStatementSyntax or ForEachVariableStatementSyntax when child == ((CommonForEachStatementSyntax)parent).Statement:
                    return "foreach loop";
                case ForStatementSyntax f when child == f.Statement || child == f.Condition || (child is ExpressionSyntax e && f.Incrementors.Contains(e)):
                    return "for loop";
                case WhileStatementSyntax:
                    return "while loop";
                case DoStatementSyntax:
                    return "do loop";
                case AnonymousFunctionExpressionSyntax lambda:
                    if (facts.IsExpressionTreeLambda(model, lambda, cancellationToken))
                    {
                        return null; // part of a larger query, translated into one SQL statement
                    }

                    return PerElementCall(lambda, model, facts, cancellationToken);
                case LocalFunctionStatementSyntax or BaseMethodDeclarationSyntax or AccessorDeclarationSyntax:
                    return null;
            }
        }

        return null;
    }

    /// <summary>A delegate passed to Enumerable.Select, List.ForEach and the like runs once per element of an in-memory sequence.</summary>
    private static string? PerElementCall(AnonymousFunctionExpressionSyntax lambda, SemanticModel model, QueryFacts facts, CancellationToken cancellationToken)
    {
        if (lambda.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } })
        {
            return null;
        }

        if (model.GetSymbolInfo(call, cancellationToken).Symbol is not IMethodSymbol method || !PerElementMethods.Contains(method.Name))
        {
            return null;
        }

        var type = method.ContainingType.OriginalDefinition;
        return QueryFacts.Is(type, facts.Enumerable) || QueryFacts.Is(type, facts.ListOfT) ? $"{method.Name} call" : null;
    }
}
