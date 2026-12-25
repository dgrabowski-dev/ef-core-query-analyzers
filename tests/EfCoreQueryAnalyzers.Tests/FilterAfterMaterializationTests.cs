using VerifyCS = EfCoreQueryAnalyzers.Tests.Verify<EfCoreQueryAnalyzers.FilterAfterMaterializationAnalyzer, EfCoreQueryAnalyzers.MoveOperatorBeforeMaterializationCodeFix>;

namespace EfCoreQueryAnalyzers.Tests;

public sealed class FilterAfterMaterializationTests
{
    [Fact]
    public Task Where_after_ToList_moves_before_it() => VerifyCS.FixAsync(
        """
        class C
        {
            List<Order> M(ShopContext db) => db.Orders.ToList().{|EFQ002:Where(o => o.Shipped)|}.ToList();
        }
        """,
        """
        class C
        {
            List<Order> M(ShopContext db) => db.Orders.Where(o => o.Shipped).ToList().ToList();
        }
        """);

    [Fact]
    public Task The_message_names_both_calls() => VerifyCS.AnalyzerAsync(
        """
        class C
        {
            IEnumerable<Order> M(ShopContext db) => db.Orders.ToArray().{|#0:Skip(20)|};
        }
        """,
        VerifyCS.Diagnostic().WithLocation(0).WithArguments("Skip", "ToArray"));

    [Theory]
    [InlineData("Count()")]
    [InlineData("Any(o => o.Total > 100)")]
    [InlineData("FirstOrDefault(o => o.Id == 7)")]
    [InlineData("SingleOrDefault(o => o.Id == 7)")]
    [InlineData("Sum(o => o.Total)")]
    public Task Reducing_operators_replace_ToList(string call) => VerifyCS.FixAsync(
        $$"""
        class C
        {
            object? M(ShopContext db) => db.Orders.Where(o => o.Shipped).ToList().{|EFQ002:{{call}}|};
        }
        """,
        $$"""
        class C
        {
            object? M(ShopContext db) => db.Orders.Where(o => o.Shipped).{{call}};
        }
        """);

    [Fact]
    public Task The_fix_title_warns_when_a_lambda_moves_into_SQL() => VerifyCS.FixAsync(
        """
        class C
        {
            List<Order> M(ShopContext db) => db.Orders.ToList().{|EFQ002:Where(o => o.Shipped)|}.ToList();
        }
        """,
        """
        class C
        {
            List<Order> M(ShopContext db) => db.Orders.Where(o => o.Shipped).ToList().ToList();
        }
        """,
        "Apply 'Where' in the database (throws at runtime if EF Core cannot translate the lambda to SQL)");

    [Fact]
    public Task The_fix_title_has_no_warning_when_nothing_needs_translating() => VerifyCS.FixAsync(
        """
        class C
        {
            int M(ShopContext db) => db.Orders.ToList().{|EFQ002:Count()|};
        }
        """,
        """
        class C
        {
            int M(ShopContext db) => db.Orders.Count();
        }
        """,
        "Apply 'Count' in the database");

    [Fact]
    public Task AsNoTracking_queries_are_still_queries() => VerifyCS.FixAsync(
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            List<Order> M(ShopContext db) => db.Orders.AsNoTracking().ToList().{|EFQ002:Skip(20)|}.ToList();
        }
        """,
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            List<Order> M(ShopContext db) => db.Orders.AsNoTracking().Skip(20).ToList().ToList();
        }
        """);

    [Fact]
    public Task Count_property_after_ToList_becomes_Count() => VerifyCS.FixAsync(
        """
        class C
        {
            int M(ShopContext db) => db.Orders.Where(o => o.Shipped).ToList().{|EFQ002:Count|};
        }
        """,
        """
        class C
        {
            int M(ShopContext db) => db.Orders.Where(o => o.Shipped).Count();
        }
        """);

    [Fact]
    public Task A_multi_line_chain_keeps_its_layout() => VerifyCS.FixAsync(
        """
        class C
        {
            List<Order> M(ShopContext db)
            {
                return db.Orders
                    .ToList()
                    .{|EFQ002:Take(10)|}
                    .ToList();
            }
        }
        """,
        """
        class C
        {
            List<Order> M(ShopContext db)
            {
                return db.Orders
                    .Take(10).ToList()
                    .ToList();
            }
        }
        """);

    [Fact]
    public Task Awaited_ToListAsync_is_reported_but_left_to_the_developer() => VerifyCS.AnalyzerAsync("""
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task<int> M(ShopContext db) => (await db.Orders.ToListAsync()).{|EFQ002:Count(o => o.Shipped)|};
        }
        """);

    [Fact]
    public Task Lists_that_did_not_come_from_a_query_are_fine() => VerifyCS.AnalyzerAsync("""
        class C
        {
            void M(ShopContext db, List<Order> orders)
            {
                var a = orders.ToList().Where(o => o.Shipped);
                var b = db.Orders.AsQueryable().Where(o => o.Shipped).ToList();
                var loaded = db.Orders.ToList();
                var c = loaded.Where(o => o.Shipped).Count(); // a deliberate second pass over loaded data
                var d = db.Orders.AsEnumerable().Where(o => o.Shipped); // AsEnumerable says "in memory from here"
                var e = db.Orders.ToList().Select(o => o.Total); // Select does not cut rows
            }
        }
        """);
}
