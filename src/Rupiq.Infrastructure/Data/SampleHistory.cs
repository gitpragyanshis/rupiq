using Rupiq.Contracts;
using Rupiq.Core;

namespace Rupiq.Infrastructure.Data;

public static class SampleHistory
{
    private static readonly string[] Merchants = ["BigBasket", "Swiggy", "Myntra", "Uber", "Airtel"];

    public static IEnumerable<Expense> Generate(Guid userId, DateOnly today, HistoryRequest request)
    {
        if (!request.IsValid())
        {
            throw new ArgumentException("Invalid spending distribution.", nameof(request));
        }

        var random = Random.Shared;
        for (int ago = 0; ago < request.Months; ago++)
        {
            var month = today.AddMonths(-ago);
            int days = DateTime.DaysInMonth(month.Year, month.Month);
            int elapsed = ago == 0 ? today.Day : days;
            int budget = (int)Math.Round(request.MonthlyRupees * (double)elapsed / days);
            for (int i = 0; i < Merchants.Length; i++)
            {
                long remaining = (long)budget * request.Percentages[i];
                // Split each category in paise, keeping the final remainder exact.
                int visits = Math.Clamp((int)(remaining / 90000), 1, i == 4 ? 4 : 24);
                for (; visits > 0 && remaining > 0; visits--)
                {
                    long amount = visits == 1 ? remaining : remaining / visits * random.Next(65, 136) / 10000 * 100;
                    remaining -= amount;
                    var expense = new Expense
                    {
                        UserId = userId,
                        CategoryId = i + 1,
                        Merchant = Merchants[i],
                        SpentOn = new DateOnly(month.Year, month.Month, random.Next(1, elapsed + 1)),
                        AmountMinor = amount
                    };
                    if (amount >= 40000 && amount % 100 == 0)
                    {
                        Itemize(expense);
                    }
                    yield return expense;
                }
            }
        }
    }

    private static void Itemize(Expense expense)
    {
        int total = checked((int)(expense.AmountMinor / 100));
        int visit = expense.SpentOn.Day / 5 + expense.SpentOn.Month;
        List<ReceiptLine> lines = [];
        void Add(string name, int rupees)
        {
            lines.Add(new(name, rupees * 100L));
            total -= rupees;
        }
        switch (expense.Merchant)
        {
            case "BigBasket":
                Add("Milk", visit % 2 == 0 ? 68 : 136);
                Add("Lentils", 145);
                if (total > 700)
                {
                    Add("Rice", 485);
                }
                if (total > 600)
                {
                    Add("Wheat flour", 285);
                    Add("Mustard oil", 179);
                }
                if (total > 750)
                {
                    Add("Cashews", 425);
                }
                if (total > 380)
                {
                    Add("Paneer", 225);
                }
                Add(visit % 2 == 0 ? "Mixed vegetables" : "Seasonal fruit", total);
                break;
            case "Swiggy":
                Add("Delivery fee", visit % 2 == 0 ? 39 : 49);
                if (total > 900)
                {
                    Add("Paneer tikka", 349);
                    Add("Garlic naan", 120);
                }
                if (total > 1100)
                {
                    Add("Chicken biryani", 549);
                }
                Add(visit % 2 == 0 ? "Sweet lassi" : "Gulab jamun", 99);
                Add(total > 750 ? "Family meal combo" : visit % 2 == 0 ? "Veg thali" : "Chicken biryani", total);
                break;
            case "Myntra":
                Add(visit % 2 == 0 ? "Cotton socks" : "Ankle socks", 149);
                if (total > 1350)
                {
                    Add("Cotton T-shirt", 499);
                }
                Add(total > 1000 ? "Running shoes" : total > 550 ? "Casual shirt" : "Cotton T-shirt", total);
                break;
            case "Uber":
                Add("Booking fee", 25);
                if (total > 750)
                {
                    Add("Toll charges", 120);
                }
                Add(total > 600 ? "Airport ride" : "City ride", total);
                break;
            case "Airtel":
                Add(total > 1000 ? "Streaming add-on" : "Data add-on", total > 1000 ? 199 : 79);
                Add(total > 700 ? "Broadband plan" : "Mobile recharge", total);
                break;
        }
        expense.Metadata = ReceiptLine.Store(null, lines.ToArray(), expense.AmountMinor)
            ?? throw new InvalidOperationException("Sample items must reconcile with the transaction total.");
    }
}
