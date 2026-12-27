namespace Rupiq.Contracts;

public sealed record ShoppingReply(string Product, string Reply, string Language, DiscoveryPlan? Plan = null);
public sealed record ShoppingIntent(string Action, string? Product = null);

public sealed record DiscoveryRequest(string Product, string Language);
public sealed record DiscoveryPlan(string Action, string Question, string[] Options);
