using System.Text.Json;
using SkiaSharp;
using Rupiq.AI.Workflows;
using Xunit;

public class ReceiptScreeningTests
{
    [Fact]
    public async Task DirectScanSkipsPreviewAndDecisionCall()
    {
        var decision = await new DirectScan().DecideAsync([], default);
        Assert.Equal(ScanDecision.Scan, decision);
    }

    [Theory]
    [InlineData(-0.01, 1, 0)]
    [InlineData(0, 1.01, 0)]
    [InlineData(0, 1, double.NaN)]
    public void RejectsInvalidThresholds(double accept, double reject, double category)
    {
        var settings = new ConfidenceThresholds { ClefAccept = accept, ClefReject = reject, PrismCategory = category };
        Assert.Throws<InvalidOperationException>(settings.Validate);
    }

    private sealed class FakeDecision(string choice, double confidence) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("https://api.sarvam.ai/v2/systemone", request.RequestUri!.AbsoluteUri);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("clef", body.RootElement.GetProperty("model").GetString());
            Assert.StartsWith("data:image/jpeg;base64,", body.RootElement.GetProperty("images")[0].GetString());
            var probabilities = new Dictionary<string, double> { [choice] = confidence };
            var json = JsonSerializer.Serialize(new
            {
                answers = new
                {
                    document = new
                    {
                        choice,
                        probabilities
                    }
                }
            });
            return new()
            {
                Content = new StringContent(json)
            };
        }
    }

    [Theory]
    [InlineData("bill", 0.75, ScanDecision.Review, 0.8, 0.9)]
    [InlineData("unrelated", 0.91, ScanDecision.Reject, 0.8, 0.9)]
    [InlineData("bill", 0.70, ScanDecision.Scan)]
    [InlineData("bill", 0.69, ScanDecision.Review)]
    [InlineData("unclear", 0.99, ScanDecision.Review)]
    [InlineData("unrelated", 0.94, ScanDecision.Review)]
    [InlineData("unrelated", 0.95, ScanDecision.Reject)]
    public async Task ScreensOnlyThroughSarvam(string choice, double probability, ScanDecision expected,
        double? accept = null, double? reject = null)
    {
        using var http = new HttpClient(new FakeDecision(choice, probability)) { BaseAddress = SarvamBills.Endpoint };
        using var image = new SKBitmap(64, 64);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var thresholds = accept is null ? new ConfidenceThresholds()
            : new ConfidenceThresholds { ClefAccept = accept.Value, ClefReject = reject!.Value };
        Assert.Equal(expected, await new ClefScreening(http, thresholds).DecideAsync(png.ToArray(), default));
    }
}
