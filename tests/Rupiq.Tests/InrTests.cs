using System.Globalization;
using System.Text.Json;
using Rupiq.Contracts;
using Xunit;

public class InrTests
{
    [Theory]
    [InlineData("0.01", 1L)]
    [InlineData("125.25", 12525L)]
    [InlineData("99999999", 9999999900L)]
    public void ConvertsExactly(string input, long expected)
    {
        var rupees = decimal.Parse(input, CultureInfo.InvariantCulture);
        Assert.True(Inr.TryToPaise(rupees, out var paise));
        Assert.Equal(expected, paise);
        Assert.Equal(rupees, Inr.ToRupees(paise));
    }

    [Fact]
    public void RejectsInvalidAmountsWithoutRounding()
    {
        foreach (var value in new[] { -1m, 0m, 0.001m, 125.251m, 99999999.01m, decimal.MaxValue })
        {
            Assert.False(Inr.TryToPaise(value, out _));
        }
    }

    [Fact]
    public void WireFormatUsesIntegerMinorUnits()
    {
        var expense = new CreateExpense("Cafe", "Dining", 12525, new DateOnly(2026, 12, 24));
        var json = JsonSerializer.Serialize(expense, JsonSerializerOptions.Web);
        Assert.Contains("\"amountMinor\":12525", json);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateExpense>(
            json.Replace("12525", "125.25"), JsonSerializerOptions.Web));
    }
}
