using Microsoft.EntityFrameworkCore;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;

internal static class SampleExpenses
{
    public static async Task SeedAsync(RupiqDbContext db)
    {
        // The sample profile and its statement are committed together, once.
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SetAuditActorAsync("seeder");
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO users (id, display_name) VALUES ({LocalProfiles.Sample}, 'Sample')
            ON CONFLICT (id) DO NOTHING
            """);
        if (inserted == 0)
        {
            var updated = await SampleHistory.BackfillAsync(db, LocalProfiles.Sample);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            Console.WriteLine($"Updated {updated} sample receipts.");
            return;
        }

        SampleHistory.Add(db, LocalProfiles.Sample, DateOnly.FromDateTime(DateTime.Today));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        Console.WriteLine("Seeded sample expenses.");
    }
}
