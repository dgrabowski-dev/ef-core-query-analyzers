using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace EfCoreQueryAnalyzers;

/// <summary>EFQ003: ToList, First, Count, SaveChanges, Find… inside an async method, where EF Core has an Async version.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SyncQueryInAsyncAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.SyncQueryInAsync);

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

            start.RegisterOperationAction(c => Analyze(c, facts), OperationKind.Invocation);
        });
    }

    private static void Analyze(OperationAnalysisContext context, QueryFacts facts)
    {
        var invocation = (IInvocationOperation)context.Operation;
        if (!facts.ExecutesQuery(invocation) || !facts.IsAsyncCounterpartAvailable(invocation, out var asyncName))
        {
            return;
        }

        // The nearest enclosing function decides: a sync lambda inside an async method is not itself async,
        // and a lambda translated to SQL is part of the outer query.
        var function = invocation.Syntax.Ancestors().FirstOrDefault(QueryFacts.IsFunction);
        if (function is AnonymousFunctionExpressionSyntax lambda && facts.IsExpressionTreeLambda(invocation.SemanticModel!, lambda, context.CancellationToken))
        {
            return;
        }

        if (QueryFacts.IsAsyncFunction(function))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.SyncQueryInAsync, QueryFacts.NameLocation(invocation.Syntax), invocation.TargetMethod.Name, asyncName));
        }
    }
}
