using Microsoft.EntityFrameworkCore;
using Rupiq.Grains.Bills;
using Rupiq.Infrastructure.Data;

internal sealed class InboxWorker(IDbContextFactory<RupiqDbContext> factory, IGrainFactory grains,
    ILogger<InboxWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stop))
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(stop);
                var ids = await db.InboxEmails.Where(m => (m.Status == "Queued" || m.Status == "Approved" || m.Status == "Reading") &&
                    db.Users.Any(u => u.Id == m.UserId && u.GuestExpiresAt > DateTimeOffset.UtcNow))
                    .OrderBy(m => m.CreatedAt).Take(8).Select(m => m.Id).ToArrayAsync(stop);
                await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = stop },
                    async (id, ct) =>
                    {
                        await grains.GetGrain<IEmailProcessingGrain>(id).ProcessAsync().WaitAsync(ct);
                    });
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("Inbox processing interrupted by {Error}", ex.GetType().Name);
            }
        }
    }
}
