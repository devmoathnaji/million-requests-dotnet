using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Shop.Api.Tests;

/// <summary>One real PostgreSQL in Docker for all tests. It is removed at the end.</summary>
public class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17.10").Build();
    private int _next;

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    /// <summary>Starts the API at one stage, with its own fresh database and the same seed data.</summary>
    public ShopApi Start(int stage, int emailDelayMs = 20, int reportLimit = 0)
    {
        var database = $"shop_{Interlocked.Increment(ref _next)}";
        var connection = _container.GetConnectionString().Replace("Database=postgres", $"Database={database}");
        return new ShopApi(stage, connection, emailDelayMs, reportLimit);
    }
}

[CollectionDefinition("shop")]
public class ShopCollection : ICollectionFixture<PostgresFixture>;

public class ShopApi(int stage, string connection, int emailDelayMs, int reportLimit) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Shop:Stage", stage.ToString());
        builder.UseSetting("Shop:ConnectionString", connection);
        builder.UseSetting("Shop:Reset", "true");
        builder.UseSetting("Shop:SeedOrders", "3000");
        builder.UseSetting("Shop:EmailDelayMs", emailDelayMs.ToString());
        builder.UseSetting("Shop:ReportLimitPerSecond", reportLimit.ToString());
    }
}
