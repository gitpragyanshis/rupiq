namespace Rupiq.Contracts;

public sealed record CouponCard(Guid Id, string Merchant, string Category, string Code, int Percent,
    long MinimumMinor, long CapMinor, DateOnly Expires, bool Redeemed, bool Expired, string Reason,
    long EstimatedSaving, string EmailBody)
{
    public bool Active => !Redeemed && !Expired;
    public long Saving(long subtotal) => Active && subtotal >= MinimumMinor
        ? Math.Min(CapMinor, subtotal * Percent / 100) : 0;
}
