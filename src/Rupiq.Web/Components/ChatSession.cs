using Rupiq.Contracts;

namespace Rupiq.Web.Components;

// Scoped to a single interactive Blazor circuit. Never cache ledger data across sessions.
public sealed class ChatSession
{
    public sealed class Thread
    {
        public string InitialDraft { get; set; } = "";
        public Guid Id { get; } = Guid.NewGuid();
        public ShoppingPrompt? FollowUp
        {
            get; set;
        }
        public List<ChatTurn> Turns { get; } = [];
        public string WaitingLanguage { get; set; } = "auto";
        public string WaitingQuestion { get; set; } = "";
        public Guid? ReceiptId
        {
            get; set;
        }
        public ChatTurn[] RecentTurns() => Turns.TakeLast(6)
            .Where(t => t.Question.Length <= 2000 && t.Answer.Length <= 4000).ToArray();
        public string Title => Turns.FirstOrDefault()?.Question ?? "New chat";
    }
    public List<Thread> Threads { get; } = [];
    public Thread Active { get; set; } = new();

    public void Record(string question, string answer, string language = "en-IN", bool smartBuy = false, Guid? searchId = null)
    {
        if (!Threads.Contains(Active))
        {
            Threads.Insert(0, Active);
        }

        if (Threads.Count > 20)
        {
            Threads.RemoveAt(Threads.Count - 1);
        }

        Active.FollowUp = null;
        Active.Turns.Add(new(question, answer, language, smartBuy, searchId));
        if (Active.Turns.Count > 50)
        {
            Active.Turns.RemoveAt(0);
        }
    }
}
