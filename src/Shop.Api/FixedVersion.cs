using Microsoft.EntityFrameworkCore;

namespace Shop.Api;

/// <summary>
/// Stages 1 to 3. Each stage adds one fix to the stage before it.
/// 1: less work per request. 2: cache. 3: queue.
/// </summary>
public static class FixedVersion
{
    public static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(10);

    public static void Map(WebApplication app, bool cache, bool queue)
    {
        app.MapGet("/products/{id:int}", async (int id, ShopDb db) =>
        {
            // Fix 1: async. The thread is free for other requests while the database works.
            var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
            return product is null ? Results.NotFound() : Results.Ok(product);
        });

        var top = app.MapGet("/categories/{category:int}/top", async (int category, ShopDb db) =>
            Results.Ok(await TopSellersAsync(db, category)));

        // Fix 2: the same answer is computed once and reused for 10 seconds.
        if (cache) top.CacheOutput(policy => policy.Expire(CacheTime));

        app.MapPost("/orders", async (OrderRequest request, ShopDb db, IEmailSender email, EmailQueue emails) =>
        {
            if (request.Problem() is { } problem) return Results.BadRequest(problem);
            if (!await db.Products.AnyAsync(p => p.Id == request.ProductId)) return Results.BadRequest("Unknown product.");

            var order = new Order { ProductId = request.ProductId, Quantity = request.Quantity, Email = request.Email!, CreatedAt = DateTime.UtcNow };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            var placed = new OrderPlaced(order.Id, order.Email);

            if (!queue)
            {
                // Still slow for the customer: the answer waits for the email.
                await email.SendAsync(order.Email, order.Id);
                return Results.Created($"/orders/{order.Id}", placed);
            }

            // Fix 3: the order is saved. The email goes to a queue and is sent in the background.
            if (!emails.TryAdd(new EmailJob(order.Email, order.Id)))
                app.Logger.LogError("Email queue is full. Email for order {OrderId} was not queued", order.Id);
            return Results.Accepted($"/orders/{order.Id}", placed);
        });
    }

    /// <summary>
    /// Fix 1: one query. The database finds the orders with an index, adds them up,
    /// sorts them and sends back only ten rows.
    /// </summary>
    public static Task<List<TopSeller>> TopSellersAsync(ShopDb db, int category) =>
        (from o in db.Orders
         join p in db.Products on o.ProductId equals p.Id
         where p.Category == category
         group o.Quantity by new { p.Id, p.Name } into g
         select new { g.Key.Id, g.Key.Name, Sold = g.Sum() })
        .OrderByDescending(x => x.Sold).ThenBy(x => x.Id)
        .Take(10)
        .Select(x => new TopSeller(x.Id, x.Name, x.Sold))
        .ToListAsync();
}
