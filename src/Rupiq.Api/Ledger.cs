using Microsoft.EntityFrameworkCore;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal sealed record Ledger(bool Sample)
{
    public Guid? GuestId
    {
        get; set;
    }
    public Guid Id => Sample ? GuestId ?? throw new InvalidOperationException("Missing guest") : LocalProfiles.Personal;

    public static Task LockAsync(RupiqDbContext db, Guid id, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({id.ToString()}, 0))", ct);

    public async Task PrepareWriteAsync(RupiqDbContext db, CancellationToken ct)
    {
        await LockAsync(db, Id, ct);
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
