namespace Shop.Api;

public record TopSeller(int ProductId, string Name, int Sold);

public record CategorySales(int Category, int Sold);

public record OrderRequest(int ProductId, int Quantity, string? Email)
{
    /// <summary>What is wrong with the request, or null when it is fine.</summary>
    public string? Problem() =>
        Quantity is < 1 or > 100 ? "Quantity must be between 1 and 100."
        : string.IsNullOrWhiteSpace(Email) || !Email.Contains('@') || Email.Length > 200 ? "A valid email is required."
        : null;
}

public record OrderPlaced(int OrderId, string Email);
