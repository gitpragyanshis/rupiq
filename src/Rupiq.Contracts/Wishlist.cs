namespace Rupiq.Contracts;

public sealed record SaveWish(Guid SearchId, decimal Target);
public sealed record WishCard(Guid Id, string Product, decimal Target, DateTimeOffset? CheckedAt,
    string? Merchant, string? Url, decimal? Cost, bool Complete, WishMatch? Match);
public sealed record WishMatch(string Merchant, string Code, DateOnly Expires, decimal Saving,
    decimal EstimatedCost, bool Complete, string? Url);
