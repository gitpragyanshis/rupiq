using Microsoft.EntityFrameworkCore;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal sealed class Ledger
{
    public bool Sample => GuestId.HasValue;
    public Guid? GuestId
    {
        get; set;
    }
    public Guid Id => GuestId ?? LocalProfiles.Personal;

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
