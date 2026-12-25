using Microsoft.EntityFrameworkCore;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal sealed record Ledger(bool Sample)
{
    public Guid Id => Sample ? LocalProfiles.Sample : LocalProfiles.Personal;

    public async Task PrepareWriteAsync(RupiqDbContext db, CancellationToken ct)
    {
        await db.SetAuditActorAsync($"profile:{Id}", ct);
        if (!Sample)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO users (id, display_name) VALUES ({Id}, 'Personal')
                ON CONFLICT (id) DO NOTHING
                """, ct);
        }
    }
}
