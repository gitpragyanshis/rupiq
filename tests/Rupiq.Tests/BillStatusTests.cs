using System.Text.Json;
using Rupiq.Contracts.Bills;
using Rupiq.Core.Bills;
using Xunit;

public class BillStatusTests
{
    [Fact]
    public void StatusRoundTripsThroughWebJson()
    {
        var status = new BillStatus(Guid.NewGuid(), nameof(BillStage.AwaitingConfirmation));
        var json = JsonSerializer.Serialize(status, JsonSerializerOptions.Web);
        Assert.Contains("\"stage\":\"AwaitingConfirmation\"", json);
        Assert.Equal(status, JsonSerializer.Deserialize<BillStatus>(json, JsonSerializerOptions.Web));
    }
}
