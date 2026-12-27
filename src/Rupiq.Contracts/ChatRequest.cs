namespace Rupiq.Contracts;

public sealed record ChatTurn(string Question, string Answer, string Language = "en-IN", bool SmartBuy = false, Guid? SearchId = null);

// The server resolves both the ledger and the optional receipt. No client-supplied balances.
public sealed record ChatRequest(string Question, ChatTurn[] History, Guid? ReceiptId = null, string Language = "auto", Guid ThreadId = default)
{
    public bool IsValid() => ChatLanguages.Valid(Language) && Question is { Length: > 0 and <= 2000 } && !string.IsNullOrWhiteSpace(Question)
        && History is { Length: <= 6 }
        && History.All(t => t?.Question is { Length: <= 2000 } && t.Answer is { Length: <= 4000 });
}

public sealed record ChatEvent(string Type, string Text = "", string? Language = null, bool Shopping = false,
    ShoppingPrompt? Prompt = null, Guid? SearchId = null);
