using VerifyCS = EfCoreQueryAnalyzers.Tests.Verify<EfCoreQueryAnalyzers.SyncQueryInAsyncAnalyzer, EfCoreQueryAnalyzers.UseAsyncQueryCodeFix>;

namespace EfCoreQueryAnalyzers.Tests;

public sealed class SyncQueryInAsyncTests
{
    [Fact]
    public Task ToList_becomes_awaited_ToListAsync_with_the_cancellation_token_and_a_using() => VerifyCS.FixAsync(
        """
        class C
        {
            async Task<List<Order>> M(ShopContext db, CancellationToken cancellationToken)
            {
                await Task.Yield();
                return db.Orders.Where(o => o.Shipped).{|EFQ003:ToList()|};
            }
        }
        """,
        """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task<List<Order>> M(ShopContext db, CancellationToken cancellationToken)
            {
                await Task.Yield();
                return await db.Orders.Where(o => o.Shipped).ToListAsync(cancellationToken);
            }
        }
        """);

    [Fact]
    public Task The_message_names_the_async_version() => VerifyCS.AnalyzerAsync(
        """
        class C
        {
            async Task M(ShopContext db)
            {
                await Task.Yield();
                var first = db.Orders.{|#0:First(o => o.Id == 1)|};
            }
        }
        """,
        VerifyCS.Diagnostic().WithLocation(0).WithArguments("First", "FirstAsync"));

    [Fact]
    public Task SaveChanges_and_Find_have_async_versions_on_the_context_and_set() => VerifyCS.FixAsync(
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task M(ShopContext db, CancellationToken ct)
            {
                var order = db.Orders.{|EFQ003:Find(1)|};
                db.{|EFQ003:SaveChanges()|};
            }
        }
        """,
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task M(ShopContext db, CancellationToken ct)
            {
                var order = await db.Orders.FindAsync(1);
                await db.SaveChangesAsync(ct);
            }
        }
        """);

    [Fact]
    public Task A_result_used_further_is_parenthesised() => VerifyCS.FixAsync(
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task<int> M(ShopContext db)
            {
                await Task.Yield();
                return db.Orders.{|EFQ003:ToList()|}.Count;
            }
        }
        """,
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task<int> M(ShopContext db)
            {
                await Task.Yield();
                return (await db.Orders.ToListAsync()).Count;
            }
        }
        """);

    [Fact]
    public Task Async_lambdas_count_and_sync_lambdas_inside_async_methods_do_not() => VerifyCS.AnalyzerAsync("""
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task M(ShopContext db, List<Order> loaded)
            {
                Func<Task<int>> handler = async () => { await Task.Yield(); return db.Orders.{|EFQ003:Count()|}; };
                var totals = loaded.Select(o => o.Total).ToList(); // in memory
                var syncWork = new Func<int>(() => db.Orders.Count()); // not async: maybe run on a background thread on purpose
                var summary = await db.Customers.Select(c => new { c.Name, Open = db.Orders.Count(o => o.CustomerId == c.Id) }).ToListAsync();
            }
        }
        """);

    [Fact]
    public Task Async_void_methods_are_async_too() => VerifyCS.FixAsync(
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async void OnSaveClicked(ShopContext db)
            {
                db.{|EFQ003:SaveChanges()|};
            }
        }
        """,
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async void OnSaveClicked(ShopContext db)
            {
                await db.SaveChangesAsync();
            }
        }
        """);

    [Fact]
    public Task FirstOrDefault_and_SingleOrDefault_become_their_async_versions() => VerifyCS.FixAsync(
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task M(ShopContext db, CancellationToken ct)
            {
                var first = db.Orders.{|EFQ003:FirstOrDefault(o => o.Shipped)|};
                var only = db.Orders.{|EFQ003:SingleOrDefault(o => o.Id == 7)|};
            }
        }
        """,
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task M(ShopContext db, CancellationToken ct)
            {
                var first = await db.Orders.FirstOrDefaultAsync(o => o.Shipped, ct);
                var only = await db.Orders.SingleOrDefaultAsync(o => o.Id == 7, ct);
            }
        }
        """);

    [Fact]
    public Task AsNoTracking_queries_are_reported_and_fixed() => VerifyCS.FixAsync(
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task<List<Order>> M(ShopContext db, CancellationToken ct)
            {
                return db.Orders.AsNoTracking().Where(o => o.Shipped).{|EFQ003:ToList()|};
            }
        }
        """,
        """
        using Microsoft.EntityFrameworkCore;

        class C
        {
            async Task<List<Order>> M(ShopContext db, CancellationToken ct)
            {
                return await db.Orders.AsNoTracking().Where(o => o.Shipped).ToListAsync(ct);
            }
        }
        """);

    [Fact]
    public Task Sync_methods_and_in_memory_data_are_fine() => VerifyCS.AnalyzerAsync("""
        class C
        {
            List<Order> Sync(ShopContext db) => db.Orders.ToList();

            async Task M(List<Order> orders)
            {
                await Task.Yield();
                var shipped = orders.Where(o => o.Shipped).ToList();
                var count = orders.AsQueryable().Count();
            }
        }
        """);
}
