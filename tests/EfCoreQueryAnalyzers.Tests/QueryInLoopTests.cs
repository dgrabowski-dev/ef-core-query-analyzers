using Microsoft.CodeAnalysis.Testing;
using VerifyCS = EfCoreQueryAnalyzers.Tests.Verify<EfCoreQueryAnalyzers.QueryInLoopAnalyzer, Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace EfCoreQueryAnalyzers.Tests;

public sealed class QueryInLoopTests
{
    [Fact]
    public Task Query_in_a_foreach_body() => VerifyCS.AnalyzerAsync("""
        class C
        {
            void M(ShopContext db, List<Customer> customers)
            {
                foreach (var customer in customers)
                {
                    var orders = db.Orders.Where(o => o.CustomerId == customer.Id).{|EFQ001:ToList()|};
                }
            }
        }
        """);

    [Fact]
    public Task AsNoTracking_and_FirstOrDefault_in_a_loop() => VerifyCS.AnalyzerAsync("""
        using Microsoft.EntityFrameworkCore;

        class C
        {
            void M(ShopContext db, List<int> ids)
            {
                foreach (var id in ids)
                {
                    var order = db.Orders.AsNoTracking().{|EFQ001:FirstOrDefault(o => o.Id == id)|};
                }
            }
        }
        """);

    [Fact]
    public Task The_message_names_the_call_and_the_loop() => VerifyCS.AnalyzerAsync(
        """
        class C
        {
            void M(ShopContext db, int[] ids)
            {
                for (var i = 0; i < ids.Length; i++)
                {
                    var order = db.Orders.{|#0:Find(ids[i])|};
                }
            }
        }
        """,
        VerifyCS.Diagnostic().WithLocation(0).WithArguments("Find", "for loop"));

    [Fact]
    public Task Every_kind_of_loop_and_executing_call() => VerifyCS.AnalyzerAsync("""
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task M(ShopContext db, List<int> ids)
            {
                var i = 0;
                while (i < 10)
                {
                    if (db.Orders.{|EFQ001:Any(o => o.Id == i)|}) { }
                    i++;
                }

                do
                {
                    var n = await db.Orders.{|EFQ001:CountAsync()|};
                    await db.{|EFQ001:SaveChangesAsync()|};
                }
                while (i-- > 0);

                foreach (var id in ids)
                {
                    db.{|EFQ001:SaveChanges()|};
                }
            }
        }
        """);

    [Fact]
    public Task Per_element_lambdas_count_as_loops() => VerifyCS.AnalyzerAsync("""
        using Microsoft.EntityFrameworkCore;

        class C
        {
            void M(ShopContext db, List<int> ids)
            {
                var orders = ids.Select(id => db.Orders.{|EFQ001:First(o => o.Id == id)|}).ToList();
                ids.ForEach(id => db.Orders.Where(o => o.Id == id).{|EFQ001:Load()|});
            }
        }
        """);

    [Fact]
    public Task A_query_foreach_nested_in_a_loop() => VerifyCS.AnalyzerAsync("""
        class C
        {
            void M(ShopContext db, List<Customer> customers)
            {
                foreach (var customer in customers)
                {
                    foreach (var order in {|EFQ001:db.Orders.Where(o => o.CustomerId == customer.Id)|})
                    {
                    }
                }
            }
        }
        """);

    [Fact]
    public Task Loading_once_before_the_loop_is_fine() => VerifyCS.AnalyzerAsync("""
        class C
        {
            void M(ShopContext db, List<int> ids)
            {
                var orders = db.Orders.Where(o => ids.Contains(o.Id)).ToList();
                foreach (var order in db.Orders.Where(o => o.Shipped).ToList())
                {
                    var total = orders.Where(o => o.CustomerId == order.CustomerId).Sum(o => o.Total);
                }

                for (var count = db.Orders.Count(); count > 0; count--) { }
            }
        }
        """);

    [Fact]
    public Task Subqueries_inside_an_expression_tree_are_one_sql_statement() => VerifyCS.AnalyzerAsync("""
        class C
        {
            void M(ShopContext db)
            {
                var summary = db.Customers
                    .Select(c => new { c.Name, Orders = db.Orders.Count(o => o.CustomerId == c.Id) })
                    .ToList();
            }
        }
        """);

    [Fact]
    public Task In_memory_queryables_are_not_database_queries() => VerifyCS.AnalyzerAsync("""
        class C
        {
            void M(List<Order> orders, List<int> ids)
            {
                foreach (var id in ids)
                {
                    var match = orders.AsQueryable().Where(o => o.Id == id).ToList();
                    var first = orders.First(o => o.Id == id);
                }
            }
        }
        """);

    [Fact]
    public Task Nothing_is_reported_without_ef_core() => VerifyCS.WithoutEfCoreAsync("""
        class C
        {
            void M(IQueryable<int> numbers, List<int> ids)
            {
                foreach (var id in ids)
                {
                    var list = numbers.Where(n => n == id).ToList();
                }
            }
        }
        """);
}
