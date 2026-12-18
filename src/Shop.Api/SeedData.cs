using Microsoft.EntityFrameworkCore;

namespace Shop.Api;

public static class SeedData
{
    public const int Products = 5000;
    public const int Categories = 20;

    /// <summary>Creates the database with the same products and orders every time.</summary>
    public static void Prepare(ShopDb db, ShopSettings settings)
    {
        if (settings.Reset) db.Database.EnsureDeleted();
        db.Database.EnsureCreated();

        if (!db.Products.Any())
        {
            var random = new Random(1);
            db.ChangeTracker.AutoDetectChangesEnabled = false;

            for (var i = 1; i <= Products; i++)
                db.Products.Add(new Product { Name = $"Product {i}", Category = i % Categories + 1, Price = 5 + random.Next(0, 20000) / 100m });
            db.SaveChanges();
            db.ChangeTracker.Clear();

            var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            for (var i = 0; i < settings.SeedOrders; i++)
            {
                // Some products sell much more than others, like in a real shop.
                var r = random.NextDouble();
                db.Orders.Add(new Order
                {
                    ProductId = 1 + (int)(Products * r * r),
                    Quantity = random.Next(1, 6),
                    Email = $"customer{random.Next(1, 20000)}@example.com",
                    CreatedAt = start.AddMinutes(i),
                });
                if (i % 10_000 == 9_999) { db.SaveChanges(); db.ChangeTracker.Clear(); }
            }
            db.SaveChanges();
            db.ChangeTracker.Clear();
            db.ChangeTracker.AutoDetectChangesEnabled = true;
        }

        // The slow version has no index on the column every query filters by. The fixed versions do.
        db.Database.ExecuteSqlRaw(settings.Stage == 0
            ? """DROP INDEX IF EXISTS "IX_Orders_ProductId";"""
            : """CREATE INDEX IF NOT EXISTS "IX_Orders_ProductId" ON "Orders" ("ProductId", "Quantity");""");
        db.Database.ExecuteSqlRaw("""ANALYZE "Orders"; ANALYZE "Products";""");
    }
}
