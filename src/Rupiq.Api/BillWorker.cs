using Microsoft.EntityFrameworkCore;
using Rupiq.Core.Bills;
using Rupiq.Grains.Bills;
using Rupiq.Infrastructure.Data;

internal sealed class BillWorker(IDbContextFactory<RupiqDbContext> factory, IGrainFactory grains,
    ILogger<BillWorker> log, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var demo = configuration.GetValue<bool>("SeedSampleData");
        BillStage[] stages = [BillStage.Uploaded, BillStage.ReadyToExtract, BillStage.Extracting, BillStage.Discarding];
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(stop))
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(stop);
                var ids = await db.Bills.Where(b => (demo ? db.Users.Any(u => u.Id == b.UserId && u.GuestExpiresAt > DateTimeOffset.UtcNow) : b.UserId == Rupiq.Core.LocalProfiles.Personal) && b.ContentHash != null && stages.Contains(b.Stage))
                    .OrderBy(b => b.UpdatedAt).Select(b => b.Id).Take(8).ToListAsync(stop);
                await Parallel.ForEachAsync(ids, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = stop },
                    async (id, ct) =>
                    {
                        try
                        {
                            await grains.GetGrain<IBillProcessingGrain>(id).ProcessAsync().WaitAsync(ct);
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            log.LogWarning("Bill {Id} will be retried after {Error}", id, ex.GetType().Name);
                        }
                    });
            }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                log.LogWarning("Receipt queue unavailable: {Error}", ex.GetType().Name);
            }
        }
    }
}
