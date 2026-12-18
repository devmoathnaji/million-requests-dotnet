using System.Threading.Channels;

namespace Shop.Api;

public interface IEmailSender
{
    Task SendAsync(string to, int orderId);
    int Sent { get; }
}

/// <summary>Stands in for a real email service. It only waits, like a slow call to another system.</summary>
public class FakeEmailSender(ShopSettings settings) : IEmailSender
{
    private int _sent;
    public int Sent => _sent;

    public async Task SendAsync(string to, int orderId)
    {
        await Task.Delay(settings.EmailDelayMs);
        Interlocked.Increment(ref _sent);
    }
}

public record EmailJob(string To, int OrderId);

/// <summary>
/// A list of emails waiting to be sent. The request only adds to the list and returns.
/// This list lives in memory: if the process stops, the waiting emails are lost.
/// A real system keeps the list in a durable queue or a database table.
/// </summary>
public class EmailQueue
{
    private readonly Channel<EmailJob> _jobs = Channel.CreateBounded<EmailJob>(100_000);

    private int _added;

    /// <summary>How many emails were put on the list since the start.</summary>
    public int Added => _added;

    public bool TryAdd(EmailJob job)
    {
        if (!_jobs.Writer.TryWrite(job)) return false;
        Interlocked.Increment(ref _added);
        return true;
    }

    public IAsyncEnumerable<EmailJob> ReadAllAsync(CancellationToken stop) => _jobs.Reader.ReadAllAsync(stop);
}

/// <summary>Sends the waiting emails in the background, up to 64 at the same time.</summary>
public class EmailWorker(EmailQueue queue, IEmailSender email, ILogger<EmailWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = stop };
        try
        {
            await Parallel.ForEachAsync(queue.ReadAllAsync(stop), options, async (job, _) =>
            {
                try { await email.SendAsync(job.To, job.OrderId); }
                catch (Exception ex) { log.LogError(ex, "Email for order {OrderId} failed", job.OrderId); }
            });
        }
        catch (OperationCanceledException) { }
    }
}
