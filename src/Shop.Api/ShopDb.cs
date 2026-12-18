using Microsoft.EntityFrameworkCore;

namespace Shop.Api;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Category { get; set; }
    public decimal Price { get; set; }
}

public class Order
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public string Email { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
}
