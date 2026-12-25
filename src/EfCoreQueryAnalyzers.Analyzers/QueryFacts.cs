using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace EfCoreQueryAnalyzers;

/// <summary>
/// The symbols the rules compare against, resolved once per compilation. Null when the compilation does not
/// reference EF Core, in which case no rule runs.
/// </summary>
internal sealed class QueryFacts
{
    /// <summary>Queryable and Enumerable methods that execute the query rather than compose it.</summary>
    private static readonly ImmutableHashSet<string> Executing = ImmutableHashSet.Create(
        "ToList", "ToArray", "ToDictionary", "ToHashSet", "ToLookup",
        "First", "FirstOrDefault", "Single", "SingleOrDefault", "Last", "LastOrDefault",
        "Count", "LongCount", "Any", "All", "Min", "Max", "Sum", "Average", "Contains",
        "ElementAt", "ElementAtOrDefault", "Aggregate",
        "ExecuteDelete", "ExecuteUpdate", "Load");

    private QueryFacts(Compilation compilation, INamedTypeSymbol queryable, INamedTypeSymbol queryableOfT, INamedTypeSymbol enumerable, INamedTypeSymbol efExtensions, INamedTypeSymbol dbContext, INamedTypeSymbol? dbSet)
    {
        Compilation = compilation;
        Queryable = queryable;
        QueryableOfT = queryableOfT;
        Enumerable = enumerable;
        EfExtensions = efExtensions;
        DbContext = dbContext;
        DbSet = dbSet;
        Expression = compilation.GetTypeByMetadataName("System.Linq.Expressions.Expression`1");
        ListOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
        CancellationToken = compilation.GetTypeByMetadataName("System.Threading.CancellationToken");
        EfRelationalExtensions = compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.RelationalQueryableExtensions");
    }

    public Compilation Compilation { get; }

    public INamedTypeSymbol Queryable { get; }

    public INamedTypeSymbol QueryableOfT { get; }

    public INamedTypeSymbol Enumerable { get; }

    public INamedTypeSymbol EfExtensions { get; }

    public INamedTypeSymbol? EfRelationalExtensions { get; }

    public INamedTypeSymbol DbContext { get; }

    public INamedTypeSymbol? DbSet { get; }

    public INamedTypeSymbol? Expression { get; }

    public INamedTypeSymbol? ListOfT { get; }

    public INamedTypeSymbol? CancellationToken { get; }

    public static QueryFacts? Create(Compilation compilation)
    {
        var efExtensions = compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions");
        var dbContext = compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.DbContext");
        var queryable = compilation.GetTypeByMetadataName("System.Linq.Queryable");
        var queryableOfT = compilation.GetTypeByMetadataName("System.Linq.IQueryable`1");
        var enumerable = compilation.GetTypeByMetadataName("System.Linq.Enumerable");
        return efExtensions is null || dbContext is null || queryable is null || queryableOfT is null || enumerable is null
            ? null
            : new QueryFacts(compilation, queryable, queryableOfT, enumerable, efExtensions, dbContext, compilation.GetTypeByMetadataName("Microsoft.EntityFrameworkCore.DbSet`1"));
    }

    public bool IsQueryable(ITypeSymbol? type) =>
        type is not null
        && (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, QueryableOfT)
            || type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, QueryableOfT)));

    /// <summary>The operation without implicit conversions, e.g. IQueryable&lt;T&gt; → IEnumerable&lt;T&gt; for Enumerable.ToList.</summary>
    public static IOperation Unwrap(IOperation operation)
    {
        while (operation is IConversionOperation { IsImplicit: true } conversion)
        {
            operation = conversion.Operand;
        }

        return operation;
    }

    /// <summary>The value an extension or instance method is called on.</summary>
    public static IOperation? ReceiverOf(IInvocationOperation invocation) =>
        invocation.Instance is { } instance ? Unwrap(instance)
        : invocation.TargetMethod.IsExtensionMethod && invocation.Arguments.Length > 0 ? Unwrap(invocation.Arguments[0].Value)
        : null;

    /// <summary>
    /// True when the call runs a database query now: an executing LINQ operator on an EF query, an EF async
    /// operator, DbSet.Find, or SaveChanges.
    /// </summary>
    public bool ExecutesQuery(IInvocationOperation invocation)
    {
        var method = invocation.TargetMethod;
        var type = method.ContainingType;

        if (Is(type, EfExtensions) || Is(type, EfRelationalExtensions))
        {
            return (method.Name.EndsWith("Async", StringComparison.Ordinal) && method.Name != "AsAsyncEnumerable") || Executing.Contains(method.Name);
        }

        if (Is(type, Queryable) || Is(type, Enumerable))
        {
            return Executing.Contains(method.Name) && IsDatabaseQuery(ReceiverOf(invocation));
        }

        if (DbSet is not null && Is(type.OriginalDefinition, DbSet) && method.Name is "Find" or "FindAsync")
        {
            return true;
        }

        return method.Name is "SaveChanges" or "SaveChangesAsync" && InheritsFrom(type, DbContext);
    }

    /// <summary>
    /// An IQueryable that is not an in-memory sequence turned into a query with AsQueryable(), where EF Core's
    /// async operators would throw and the rules would only be noise.
    /// </summary>
    public bool IsDatabaseQuery(IOperation? operation)
    {
        if (operation is null || !IsQueryable(operation.Type))
        {
            return false;
        }

        for (var current = operation; current is IInvocationOperation call; current = ReceiverOf(call))
        {
            if (call.TargetMethod.Name == "AsQueryable" && Is(call.TargetMethod.ContainingType, Queryable))
            {
                return false;
            }

            if (ReceiverOf(call) is null)
            {
                break;
            }
        }

        return true;
    }

    public bool IsAsyncCounterpartAvailable(IInvocationOperation invocation, out string asyncName)
    {
        var method = invocation.TargetMethod;
        asyncName = method.Name + "Async";
        if (method.Name.EndsWith("Async", StringComparison.Ordinal))
        {
            return false;
        }

        if (Is(method.ContainingType, Queryable) || Is(method.ContainingType, Enumerable) || Is(method.ContainingType, EfExtensions))
        {
            return !EfExtensions.GetMembers(asyncName).IsEmpty;
        }

        return method.Name is "SaveChanges" or "Find" && !method.ContainingType.GetMembers(asyncName).IsEmpty;
    }

    /// <summary>True when the lambda is translated to SQL (an expression tree) rather than run as code.</summary>
    public bool IsExpressionTreeLambda(SemanticModel model, AnonymousFunctionExpressionSyntax lambda, CancellationToken cancellationToken) =>
        Expression is not null && model.GetTypeInfo(lambda, cancellationToken).ConvertedType?.OriginalDefinition is { } converted && Is(converted, Expression);

    public static bool Is(ITypeSymbol? type, ITypeSymbol? expected) =>
        type is not null && expected is not null && SymbolEqualityComparer.Default.Equals(type, expected);

    public static bool InheritsFrom(ITypeSymbol? type, ITypeSymbol expected)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, expected))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>From the method name to the end of the call: "ToList()" in "db.Orders.Where(…).ToList()".</summary>
    public static Location NameLocation(SyntaxNode node)
    {
        var name = node switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => member.Name,
            InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding } => binding.Name,
            MemberAccessExpressionSyntax member => member.Name,
            _ => null,
        };

        return name is null
            ? node.GetLocation()
            : Location.Create(node.SyntaxTree, Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(name.SpanStart, node.Span.End));
    }

    public static bool IsAsyncFunction(SyntaxNode? function) => function switch
    {
        MethodDeclarationSyntax method => method.Modifiers.Any(SyntaxKind.AsyncKeyword),
        LocalFunctionStatementSyntax local => local.Modifiers.Any(SyntaxKind.AsyncKeyword),
        AnonymousFunctionExpressionSyntax lambda => lambda.AsyncKeyword.IsKind(SyntaxKind.AsyncKeyword),
        _ => false,
    };

    public static bool IsFunction(SyntaxNode node) =>
        node is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax or AccessorDeclarationSyntax;
}
