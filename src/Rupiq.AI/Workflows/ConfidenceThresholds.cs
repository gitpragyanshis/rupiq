namespace Rupiq.AI.Workflows;

public sealed class ConfidenceThresholds
{
    public double ClefAccept { get; init; } = 0.70;
    public double ClefReject { get; init; } = 0.95;
    public double PrismInbox { get; init; } = 0.70;
    public double PrismCategory { get; init; } = 0.70;

    public void Validate()
    {
        Check(ClefAccept, nameof(ClefAccept));
        Check(ClefReject, nameof(ClefReject));
        Check(PrismInbox, nameof(PrismInbox));
        Check(PrismCategory, nameof(PrismCategory));
    }

    private static void Check(double value, string name)
    {
        if (!double.IsFinite(value) || value is < 0 or > 1)
        {
            throw new InvalidOperationException($"Sarvam:ConfidenceThresholds:{name} must be between 0 and 1.");
        }
    }
}
