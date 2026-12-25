using Microsoft.EntityFrameworkCore;

namespace Shop;

/// <summary>Each method shows one mistake; the comment names the warning the build reports.</summary>
public sealed class ReportService(ShopContext db)
{
    // EFQ001: one query per customer.
    public Dictionary<string, decimal> TotalsPerCustomer(List<Customer> customers)
    {
        var totals = new Dictionary<string, decimal>();
        foreach (var customer in customers)
        {
            totals[customer.Name] = db.Orders.Where(o => o.CustomerId == customer.Id).Sum(o => o.Total);
        }

        return totals;
    }

    // EFQ001: Find once per id.
    public List<Order?> OrdersById(IEnumerable<int> ids) => ids.Select(id => db.Orders.Find(id)).ToList();

    // EFQ002: every order is loaded to count the shipped ones.
    public int ShippedCount() => db.Orders.ToList().Count(o => o.Shipped);

    // EFQ002: every order is loaded to show one page.
    public List<Order> Page(int page) => db.Orders.OrderBy(o => o.Id).ToList().Skip(page * 20).Take(20).ToList();

    // EFQ003: the thread waits for the database.
    public async Task<List<Order>> UnshippedAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        return db.Orders.Where(o => !o.Shipped).ToList();
    }

    // EFQ003: SaveChanges in an async method.
    public async Task ShipAsync(int orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstAsync(o => o.Id == orderId, cancellationToken);
        order.Shipped = true;
        db.SaveChanges();
    }

    // No warnings: one query, the database does the filtering, async all the way.
    public async Task<Dictionary<int, decimal>> TotalsAsync(IReadOnlyCollection<int> customerIds, CancellationToken cancellationToken) =>
        await db.Orders
            .Where(o => customerIds.Contains(o.CustomerId))
            .GroupBy(o => o.CustomerId)
            .Select(g => new { g.Key, Total = g.Sum(o => o.Total) })
            .ToDictionaryAsync(x => x.Key, x => x.Total, cancellationToken);
}
