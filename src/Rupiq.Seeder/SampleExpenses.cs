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
            Console.WriteLine("Sample profile already exists. Skipping sample expenses.");
            return;
        }

        string[] merchants = ["BigBasket", "Swiggy", "Myntra", "Uber", "Airtel"];
        int[] costs = [1850,620,1299,310,899,2400,480,1750,285,1199,965,850,2190,440,699,
            1450,395,890,560,1499,1270,725,1590,340,599,1180,350,799,210,439];
        for (int month = 10; month <= 12; month++)
        {
            for (int day = 1; day <= (month == 12 ? 24 : 30); day++)
            {
                int index = (day - 1) % merchants.Length;
                db.Expenses.Add(new Expense
                {
                    UserId = LocalProfiles.Sample,
                    SpentOn = new DateOnly(2026, month, day),
                    Merchant = merchants[index],
                    CategoryId = index + 1, // Matches the permanent category IDs in InitialSchema.
                    AmountMinor = 100L * (month == 12 ? costs[day - 1] : costs[(day * 7 + month) % 30] + (month == 11 ? 180 : 40))
                });
            }
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        Console.WriteLine("Seeded sample expenses.");
    }
}
