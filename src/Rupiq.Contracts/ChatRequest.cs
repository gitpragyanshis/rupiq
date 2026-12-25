namespace Rupiq.Contracts;

public sealed record ChatTurn(string Question, string Answer);

// The server resolves both the ledger and the optional receipt. No client-supplied balances.
public sealed record ChatRequest(string Question, ChatTurn[] History, Guid? ReceiptId = null)
{
    public bool IsValid() => Question is { Length: > 0 and <= 2000 } && !string.IsNullOrWhiteSpace(Question)
        && History is { Length: <= 6 }
        && History.All(t => t?.Question is { Length: <= 2000 } && t.Answer is { Length: <= 4000 });
}
