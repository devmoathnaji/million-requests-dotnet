using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Shop.Api;

var builder = WebApplication.CreateBuilder(args);

var settings = builder.Configuration.GetSection("Shop").Get<ShopSettings>() ?? new ShopSettings();
builder.Services.AddSingleton(settings);

builder.Services.AddDbContextPool<ShopDb>(o => o.UseNpgsql(settings.ConnectionString));

builder.Services.AddSingleton<IEmailSender, FakeEmailSender>();
builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddHostedService<EmailWorker>();
builder.Services.AddOutputCache();

// Fix 4: one client cannot call the expensive report more than a few times per second.
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy("reports", http =>
    {
        if (settings.ReportLimitPerSecond <= 0) return RateLimitPartition.GetNoLimiter("");
        var client = http.Request.Headers["X-Client"].FirstOrDefault() ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(client, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = settings.ReportLimitPerSecond,
            Window = TimeSpan.FromSeconds(1),
        });
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    SeedData.Prepare(scope.ServiceProvider.GetRequiredService<ShopDb>(), settings);

app.UseRateLimiter();
if (settings.Stage >= 2) app.UseOutputCache();

if (settings.Stage == 0) SlowVersion.Map(app);
else FixedVersion.Map(app, cache: settings.Stage >= 2, queue: settings.Stage >= 3);

// An expensive report that reads every order. The same in every stage, and never cached.
app.MapGet("/reports/sales", async (ShopDb db) =>
    Results.Ok(await (from o in db.Orders
                      join p in db.Products on o.ProductId equals p.Id
                      group o.Quantity by p.Category into g
                      orderby g.Key
                      select new CategorySales(g.Key, g.Sum())).ToListAsync()))
    .RequireRateLimiting("reports");

app.MapGet("/stats", (IEmailSender email, EmailQueue emails) =>
    Results.Ok(new { stage = settings.Stage, emailsSent = email.Sent, emailsWaiting = Math.Max(0, emails.Added - email.Sent) }));

app.Run();

public partial class Program;
