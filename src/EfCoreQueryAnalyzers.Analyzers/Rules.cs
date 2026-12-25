using Microsoft.CodeAnalysis;

namespace EfCoreQueryAnalyzers;

internal static class Rules
{
    private const string Category = "Performance";
    private const string HelpBase = "https://github.com/dgrabowski-dev/ef-core-query-analyzers/blob/main/docs/rules/";

    public static readonly DiagnosticDescriptor QueryInLoop = new(
        id: "EFQ001",
        title: "Database query inside a loop",
        messageFormat: "'{0}' runs a database query on every iteration of this {1}; load the data once, before the loop",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A query executed inside a loop makes one round trip per item (the N+1 problem). Load everything the loop needs in one query, for example with Where(x => ids.Contains(x.Id)), Include, or a join, then look items up in memory.",
        helpLinkUri: HelpBase + "EFQ001.md");

    public static readonly DiagnosticDescriptor FilterAfterMaterialization = new(
        id: "EFQ002",
        title: "Query operator applied after the results were loaded",
        messageFormat: "'{0}' runs in memory after '{1}' loaded every row; call '{0}' on the query, before '{1}'",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "ToList and ToArray execute the query. Filtering, paging or counting afterwards loads every row from the database first. Applying the operator to the query lets the database do it. The code fix moves it. A moved lambda must then translate to SQL: if EF Core cannot translate it, the query throws at runtime instead of running in memory.",
        helpLinkUri: HelpBase + "EFQ002.md");

    public static readonly DiagnosticDescriptor SyncQueryInAsync = new(
        id: "EFQ003",
        title: "Synchronous database call in an async method",
        messageFormat: "'{0}' blocks a thread while the database works; use '{1}' in this async method",
        category: Category,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Synchronous EF Core calls block the calling thread for the whole round trip. In an async method this wastes the thread pool under load. The code fix awaits the async version and passes the method's CancellationToken when it has one.",
        helpLinkUri: HelpBase + "EFQ003.md");
}
