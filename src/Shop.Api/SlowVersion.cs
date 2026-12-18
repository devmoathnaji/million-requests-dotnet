using Microsoft.EntityFrameworkCore;

namespace Shop.Api;

/// <summary>
/// Stage 0. The API works and gives right answers, but it does too much work per request.
/// The mistakes are marked. They are common ones, not invented ones.
/// </summary>
public static class SlowVersion
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/products/{id:int}", (int id, ShopDb db) =>
        {
            var product = db.Products.Find(id); // Mistake: blocks a thread while the database works.
            return product is null ? Results.NotFound() : Results.Ok(product);
        });

        app.MapGet("/categories/{category:int}/top", (int category, ShopDb db) =>
        {
            var products = db.Products.Where(p => p.Category == category).ToList();
            var ids = products.Select(p => p.Id).ToList();

            // Mistake: no index on ProductId, so the database reads every order.
            // Mistake: all matching orders come into memory, and C# does the adding up.
            var orders = db.Orders.Where(o => ids.Contains(o.ProductId)).ToList();

            var top = orders
                .GroupBy(o => o.ProductId)
                .Select(g => new { ProductId = g.Key, Sold = g.Sum(o => o.Quantity) })
                .OrderByDescending(x => x.Sold).ThenBy(x => x.ProductId)
                .Take(10)
                .Select(x => new TopSeller(x.ProductId, products.First(p => p.Id == x.ProductId).Name, x.Sold))
                .ToList();
            return Results.Ok(top);
        });

        app.MapPost("/orders", (OrderRequest request, ShopDb db, IEmailSender email) =>
        {
            if (request.Problem() is { } problem) return Results.BadRequest(problem);
            if (!db.Products.Any(p => p.Id == request.ProductId)) return Results.BadRequest("Unknown product.");

            var order = new Order { ProductId = request.ProductId, Quantity = request.Quantity, Email = request.Email!, CreatedAt = DateTime.UtcNow };
            db.Orders.Add(order);
            db.SaveChanges();

            // Mistake: the customer waits for the email, and .Wait() holds a thread the whole time.
            email.SendAsync(order.Email, order.Id).Wait();

            return Results.Created($"/orders/{order.Id}", new OrderPlaced(order.Id, order.Email));
        });
    }
}
