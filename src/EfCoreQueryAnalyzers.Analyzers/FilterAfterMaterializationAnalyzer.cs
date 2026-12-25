using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace EfCoreQueryAnalyzers;

/// <summary>EFQ002: db.Orders.ToList().Where(…), .ToList().Count(), .ToList().Count and friends.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FilterAfterMaterializationAnalyzer : DiagnosticAnalyzer
{
    /// <summary>Operators that keep a sequence; the fix moves them before ToList.</summary>
    internal static readonly ImmutableHashSet<string> Composing = ImmutableHashSet.Create("Where", "Take", "Skip", "OrderBy", "OrderByDescending", "Distinct");

    /// <summary>Operators that reduce to one value; the fix drops the ToList.</summary>
    internal static readonly ImmutableHashSet<string> Reducing = ImmutableHashSet.Create(
        "Any", "All", "Count", "LongCount", "First", "FirstOrDefault", "Single", "SingleOrDefault", "Last", "LastOrDefault", "Min", "Max", "Sum", "Average", "Contains");

    internal static readonly ImmutableHashSet<string> Materializing = ImmutableHashSet.Create("ToList", "ToArray", "ToListAsync", "ToArrayAsync");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rules.FilterAfterMaterialization);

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
            start.RegisterOperationAction(c => AnalyzeCountProperty(c, facts), OperationKind.PropertyReference);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, QueryFacts facts)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        if (!QueryFacts.Is(method.ContainingType, facts.Enumerable) || !(Composing.Contains(method.Name) || Reducing.Contains(method.Name)))
        {
            return;
        }

        if (MaterializedQuery(QueryFacts.ReceiverOf(invocation), facts) is { } materializer)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.FilterAfterMaterialization, QueryFacts.NameLocation(invocation.Syntax), method.Name, materializer));
        }
    }

    /// <summary>List&lt;T&gt;.Count or array Length straight after ToList/ToArray: count in the database instead.</summary>
    private static void AnalyzeCountProperty(OperationAnalysisContext context, QueryFacts facts)
    {
        var property = (IPropertyReferenceOperation)context.Operation;
        if (property.Property.Name is not ("Count" or "Length") || property.Instance is null)
        {
            return;
        }

        if (MaterializedQuery(QueryFacts.Unwrap(property.Instance), facts) is { } materializer)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.FilterAfterMaterialization, QueryFacts.NameLocation(property.Syntax), property.Property.Name, materializer));
        }
    }

    /// <summary>"ToList" when the operation is db-query.ToList() (or await db-query.ToListAsync()); otherwise null.</summary>
    private static string? MaterializedQuery(IOperation? operation, QueryFacts facts)
    {
        if (operation is IAwaitOperation awaited)
        {
            operation = QueryFacts.Unwrap(awaited.Operation);
        }

        if (operation is IParenthesizedOperation parenthesized)
        {
            operation = QueryFacts.Unwrap(parenthesized.Operand);
        }

        return operation is IInvocationOperation call
            && Materializing.Contains(call.TargetMethod.Name)
            && facts.IsDatabaseQuery(QueryFacts.ReceiverOf(call))
            ? call.TargetMethod.Name
            : null;
    }
}
