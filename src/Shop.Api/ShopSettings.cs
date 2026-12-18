namespace Shop.Api;

public class ShopSettings
{
    /// <summary>
    /// Which version of the API runs.
    /// 0 = the slow first version, 1 = less work per request, 2 = plus cache, 3 = plus queue.
    /// </summary>
    public int Stage { get; set; }

    /// <summary>How long the fake email service takes to send one email.</summary>
    public int EmailDelayMs { get; set; } = 150;

    /// <summary>How many orders the database starts with.</summary>
    public int SeedOrders { get; set; } = 60000;

    /// <summary>Requests per second one client may send to the report endpoint. 0 = no limit.</summary>
    public int ReportLimitPerSecond { get; set; }

    /// <summary>true = delete the database at start and build it again, so every run starts with the same data.</summary>
    public bool Reset { get; set; }

    public string ConnectionString { get; set; } = "";
}
