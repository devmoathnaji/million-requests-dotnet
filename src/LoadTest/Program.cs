using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

// Sends many requests to the shop API and measures how long each one takes.
// Use: LoadTest --url http://localhost:5200 --requests 1000000 --connections 200 --label stage0
//      add --noisy 50 to run 50 more connections that hammer the report endpoint as one bad client.

var url = Arg("--url", "http://localhost:5200");
var total = int.Parse(Arg("--requests", "1000000"));
var connections = int.Parse(Arg("--connections", "200"));
var noisy = int.Parse(Arg("--noisy", "0"));
var label = Arg("--label", "run");
var output = Arg("--out", "results");

const int Products = 5000, Categories = 20;

using var http = new HttpClient(new SocketsHttpHandler
{
    MaxConnectionsPerServer = connections + noisy,
    PooledConnectionLifetime = Timeout.InfiniteTimeSpan,
})
{ BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(120) };

// Warm up, not measured: the first requests pay for start-up work.
await Task.WhenAll(Enumerable.Range(0, 16).Select(async i =>
{
    for (var n = 0; n < 50; n++) (await http.GetAsync($"/products/{i * 50 + n + 1}")).Dispose();
}));

var kinds = new[] { "top sellers", "product", "order" };
var times = new long[total];          // ticks, one per request
var kindOf = new byte[total];
var statuses = new int[600];
var failures = 0;
var next = -1;
var noisyTimes = new List<long>();
var noisyStatuses = new int[600];
using var stopNoisy = new CancellationTokenSource();

Console.WriteLine($"{label}: sending {total:N0} requests on {connections} connections to {url}" + (noisy > 0 ? $", plus {noisy} noisy connections" : ""));
var clock = Stopwatch.StartNew();

var noisyTasks = Enumerable.Range(0, noisy).Select(_ => Task.Run(async () =>
{
    var mine = new List<long>();
    while (!stopNoisy.IsCancellationRequested)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/reports/sales");
            request.Headers.Add("X-Client", "noisy");
            using var response = await http.SendAsync(request);
            Interlocked.Increment(ref noisyStatuses[(int)response.StatusCode]);
        }
        catch { Interlocked.Increment(ref noisyStatuses[599]); }
        mine.Add(Stopwatch.GetTimestamp() - start);
    }
    lock (noisyTimes) noisyTimes.AddRange(mine);
})).ToArray();

var workers = Enumerable.Range(0, connections).Select(worker => Task.Run(async () =>
{
    var random = new Random(worker + 1);
    while (true)
    {
        var i = Interlocked.Increment(ref next);
        if (i >= total) return;

        // The mix: 70% top sellers of a category, 25% one product, 5% new orders.
        var dice = random.Next(100);
        var kind = dice < 70 ? 0 : dice < 95 ? 1 : 2;
        var start = Stopwatch.GetTimestamp();
        try
        {
            using var response = kind switch
            {
                0 => await http.GetAsync($"/categories/{random.Next(1, Categories + 1)}/top"),
                1 => await http.GetAsync($"/products/{random.Next(1, Products + 1)}"),
                _ => await http.PostAsJsonAsync("/orders", new { productId = random.Next(1, Products + 1), quantity = random.Next(1, 4), email = $"buyer{i}@example.com" }),
            };
            Interlocked.Increment(ref statuses[(int)response.StatusCode]);
        }
        catch
        {
            Interlocked.Increment(ref failures);
        }
        times[i] = Stopwatch.GetTimestamp() - start;
        kindOf[i] = (byte)kind;

        if ((i + 1) % 100_000 == 0) Console.WriteLine($"  {i + 1:N0} done after {clock.Elapsed.TotalSeconds:N0} s");
    }
})).ToArray();

await Task.WhenAll(workers);
clock.Stop();
stopNoisy.Cancel();
await Task.WhenAll(noisyTasks);

// How long after the last request the API still had emails to send (stage 3 sends them in the background).
double? emailsDoneAfter = null;
int emailsSent = 0;
try
{
    var wait = Stopwatch.StartNew();
    while (wait.Elapsed < TimeSpan.FromMinutes(10))
    {
        var stats = await http.GetFromJsonAsync<JsonElement>("/stats");
        emailsSent = stats.GetProperty("emailsSent").GetInt32();
        if (stats.GetProperty("emailsWaiting").GetInt32() == 0) { emailsDoneAfter = wait.Elapsed.TotalSeconds; break; }
        await Task.Delay(500);
    }
}
catch { }

var statusCounts = statuses.Select((count, code) => (code, count)).Where(x => x.count > 0).ToDictionary(x => x.code.ToString(), x => x.count);
var ok = statusCounts.Where(kv => kv.Key[0] == '2').Sum(kv => kv.Value);
var result = new
{
    label,
    requests = total,
    connections,
    noisyConnections = noisy,
    seconds = Math.Round(clock.Elapsed.TotalSeconds, 1),
    requestsPerSecond = Math.Round(total / clock.Elapsed.TotalSeconds),
    ok,
    failed = total - ok,
    statusCounts,
    connectionErrors = failures,
    all = Summary(times),
    byKind = kinds.Select((name, k) => new { name, summary = Summary(times.Where((_, i) => kindOf[i] == k).ToArray()) }).ToDictionary(x => x.name, x => x.summary),
    emailsSent,
    emailsDoneSecondsAfterTest = emailsDoneAfter,
    noisy = noisy == 0 ? null : new
    {
        requests = noisyTimes.Count,
        statusCounts = noisyStatuses.Select((count, code) => (code, count)).Where(x => x.count > 0).ToDictionary(x => x.code.ToString(), x => x.count),
        times = Summary(noisyTimes.ToArray()),
    },
};

var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
Directory.CreateDirectory(output);
File.WriteAllText(Path.Combine(output, label + ".json"), json);
Console.WriteLine(json);
return;

string Arg(string name, string fallback)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : fallback;
}

// Times in milliseconds. p95 = 95 of 100 requests were this fast or faster.
static object Summary(long[] measured)
{
    if (measured.Length == 0) return new { count = 0 };
    var ticks = (long[])measured.Clone(); // sorting must not change the caller's array
    Array.Sort(ticks);
    double Ms(double share) => Math.Round(ticks[Math.Min(ticks.Length - 1, (int)(ticks.Length * share))] * 1000.0 / Stopwatch.Frequency, 1);
    return new { count = ticks.Length, p50 = Ms(0.50), p95 = Ms(0.95), p99 = Ms(0.99), max = Ms(1.0) };
}
