using System.Net;
using Microsoft.EntityFrameworkCore;
using Rupiq.Infrastructure.Data;

internal sealed record DemoLimits(int RequestsPerMinute = 12, int RequestsPerDay = 80, int ScansPerDay = 10);

// Count provider calls, since a single message can trigger several model requests.
// One atomic reservation covers all visitors and background bill workers.
internal sealed class DemoUsageHandler(DemoBudget budget) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        // Allow status and results reads for jobs already paid for.
        if (request.Method != HttpMethod.Get)
        {
            var scan = request.RequestUri!.AbsolutePath == "/doc-ai/v1/job/extract" ? 1 : 0;
            if (!await budget.Reserve(scan, ct))
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests) { RequestMessage = request };
            }
        }
        return await base.SendAsync(request, ct);
    }

}

internal sealed class DemoBudget(IDbContextFactory<RupiqDbContext> factory, DemoLimits limits)
{
    public async Task<bool> Reserve(int scan, CancellationToken ct)
    {
        if (limits.RequestsPerMinute <= 0 || limits.RequestsPerDay <= 0 || scan > limits.ScansPerDay)
        {
            return false;
        }
        await using var db = await factory.CreateDbContextAsync(ct);
        var reserved = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO demo_ai_usage AS u (usage_day, minute_start, minute_calls, daily_calls, daily_scans)
            VALUES ((now() AT TIME ZONE 'UTC')::date, date_trunc('minute', now()), 1, 1, {scan})
            ON CONFLICT (usage_day) DO UPDATE SET
                minute_start = excluded.minute_start,
                minute_calls = CASE WHEN u.minute_start < excluded.minute_start THEN 1 ELSE u.minute_calls + 1 END,
                daily_calls = u.daily_calls + 1,
                daily_scans = u.daily_scans + excluded.daily_scans
            WHERE u.daily_calls < {limits.RequestsPerDay}
              AND (excluded.daily_scans = 0 OR u.daily_scans < {limits.ScansPerDay})
              AND (u.minute_start < excluded.minute_start OR u.minute_calls < {limits.RequestsPerMinute})
            """, ct);
        return reserved == 1;
    }
}
