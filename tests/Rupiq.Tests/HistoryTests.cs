using Rupiq.Contracts;
using Rupiq.Infrastructure.Data;
using Xunit;

public class HistoryTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void HistoryHonorsSharesAndProratesCurrentMonth(int months)
    {
        var today = new DateOnly(2028, 2, 1);
        var guest = Guid.NewGuid();
        var request = new HistoryRequest(months, 29000, [0, 30, 40, 10, 20]);
        var rows = SampleHistory.Generate(guest, today, request).ToArray();
        Assert.All(rows, row =>
        {
            Assert.Equal(guest, row.UserId);
            Assert.InRange(row.SpentOn, today.AddMonths(1 - months), today);
            Assert.True(row.AmountMinor > 0);
            if (row.Metadata != null)
            {
                Assert.NotEmpty(ReceiptLine.Read(row.Metadata, row.AmountMinor));
            }
        });
        var periods = rows.GroupBy(row => (row.SpentOn.Year, row.SpentOn.Month)).ToArray();
        Assert.Equal(months, periods.Length);
        foreach (var period in periods)
        {
            int budget = period.Key == (2028, 2) ? 1000 : 29000;
            for (int i = 0; i < request.Percentages.Length; i++)
            {
                Assert.Equal(budget * request.Percentages[i], period.Where(e => e.CategoryId == i + 1).Sum(e => e.AmountMinor));
            }
        }
    }

    [Fact]
    public void RejectsUnsupportedSettings()
    {
        var request = new HistoryRequest(3, 50000, [100, 0, 0, 0, 0]);
        Assert.True(request.IsValid());
        Assert.False((request with
        {
            Months = 12
        }).IsValid());
        Assert.False((request with
        {
            MonthlyRupees = 0
        }).IsValid());
        Assert.False((request with
        {
            Percentages = [100]
        }).IsValid());
        Assert.False((request with
        {
            Percentages = [-1, 1, 100, 0, 0]
        }).IsValid());
        Assert.False((request with
        {
            Percentages = [99, 0, 0, 0, 0]
        }).IsValid());
    }
}
