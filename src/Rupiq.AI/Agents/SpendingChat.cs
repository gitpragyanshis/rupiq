using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Rupiq.Contracts;

namespace Rupiq.AI.Workflows;

public sealed class SpendingChat(HttpClient client, SarvamSettings? configuration = null)
{
    private readonly SarvamSettings settings = configuration ?? SarvamSettings.Default;

    public async Task<(string Language, IAsyncEnumerable<string> Stream)> Localized(
        ChatRequest request, SpendingTools tools, CancellationToken ct, string? selectedItem = null)
    {
        tools.Spellings = (merchant, token) => MerchantSpellings.Get(client, settings.Models.ToolCalling, merchant, token);
        var languages = new LanguageService(client, settings);
        var language = request.Language;
        if (language == "auto" && languages.Enabled)
        {
            var previous = tools.Memory.LastLanguage ?? request.History.LastOrDefault()?.Language;
            language = ChatLanguages.FollowUpLanguage(request.Question, previous) ?? "auto";
        }
        tools.ReplyLanguage = language == "auto" ? "en-IN" : language;
        if (selectedItem != null)
        {
            if (language == "auto")
            {
                language = await languages.Detect(request.Question, ct);
            }
            tools.ReplyLanguage = language;
            tools.Memory.LastLanguage = language;
            tools.SeparateFacts = language != "en-IN";
            var summary = await tools.SelectedItem(selectedItem, ct);
            if (language == "en-IN" || tools.LocalizedReply)
            {
                return (language, Single(summary));
            }
            return await TranslateReply(languages, tools, summary, language, ct);
        }
        if (language == "en-IN" || !languages.Enabled)
        {
            if (!languages.Enabled && language is not ("auto" or "en-IN"))
            {
                return ("en-IN", Single("Translation is unavailable. Try asking in English."));
            }
            tools.Memory.LastLanguage = "en-IN";
            return ("en-IN", WithLimitNotice(Reply(request, tools, ct), ct));
        }
        if (language == "auto")
        {
            if (await SpendingShortcuts.Answer(request, tools, ct) is { } local)
            {
                tools.Memory.LastLanguage = "en-IN";
                return ("en-IN", Single(local));
            }
            language = await languages.Detect(request.Question, ct);
            tools.ReplyLanguage = language;
        }
        tools.Memory.LastLanguage = language;
        if (language == "en-IN")
        {
            return (language, WithLimitNotice(Reply(request, tools, ct), ct));
        }

        tools.SeparateFacts = true;
        // The suggested prompts are English even when the requested reply language changes.
        var prose = await SpendingShortcuts.Answer(request, tools, ct);
        if (prose == null)
        {
            // Route Latin-script questions directly. Translation expects native-script input.
            var routingText = IsLatinText(request.Question)
                ? request.Question
                : await languages.Translate(request.Question, language, "en-IN", ct);
            // Keep the user's original name for item matching when translation changes scripts.
            tools.OriginalText = request.Question;
            var answer = new System.Text.StringBuilder();
            await foreach (var chunk in Reply(request with
            {
                Question = routingText,
                Language = language
            }, tools, ct, request.Question))
            {
                answer.Append(chunk);
            }
            prose = answer.ToString();
        }
        if (tools.LocalizedReply)
        {
            return (language, Single(prose));
        }
        return await TranslateReply(languages, tools, prose, language, ct);
    }

    private static async Task<(string Language, IAsyncEnumerable<string> Stream)> TranslateReply(
        LanguageService languages, SpendingTools tools, string prose, string language, CancellationToken ct)
    {
        try
        {
            var translated = await languages.Translate(prose, "en-IN", language, ct);
            return (language, Single(tools.Assemble(translated)));
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or InvalidDataException or JsonException or TaskCanceledException)
        {
            return ("en-IN", Single("Translation unavailable.\n" + tools.Assemble(prose)));
        }
    }

    // Once streaming starts the response status is already committed.
    private static async IAsyncEnumerable<string> WithLimitNotice(IAsyncEnumerable<string> source,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await using var stream = source.GetAsyncEnumerator(ct);
        while (true)
        {
            bool limited = false;
            try
            {
                if (!await stream.MoveNextAsync())
                {
                    yield break;
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                limited = true;
            }
            if (limited)
            {
                yield return "AI usage limit reached. Try later or ask a basic question like ‘How much did I spend?’";
                yield break;
            }
            yield return stream.Current;
        }
    }

    private static bool IsLatinText(string text) =>
        text.Any(char.IsAsciiLetter) && !text.Any(c => char.IsLetter(c) && c > '\u024f');

    private static IAsyncEnumerable<string> Single(string value) => new[] { value }.ToAsyncEnumerable();

    public async IAsyncEnumerable<string> Reply(ChatRequest request, SpendingTools tools, [EnumeratorCancellation] CancellationToken ct, string? originalQuestion = null)
    {
        tools.Spellings ??= (merchant, token) => MerchantSpellings.Get(client, settings.Models.ToolCalling, merchant, token);
        if (await SpendingShortcuts.Answer(request, tools, ct) is { } local)
        {
            yield return local;
            yield break;
        }
        if (client.BaseAddress != SarvamBills.Endpoint || !client.DefaultRequestHeaders.Contains("api-subscription-key"))
        {
            yield return tools.HasReceipt ? tools.ReceiptDetails() :
                "Rupiq AI chat is unavailable. I can still show your monthly total, top category or biggest purchase.";
            yield break;
        }

        string? answer = null;
        bool coaching = false;
        SpendingPeriod? Resolve(string period) => SpendingPeriod.Resolve(period, tools.Today, originalQuestion ?? request.Question, tools.Memory.Filter);
        SpendingPeriod? Requested(string period)
        {
            var suffix = SpendingPeriod.Suffix.Match(request.Question.Trim().TrimEnd('?', '.', '!'));
            return suffix.Success && !request.Question.Contains("since ", StringComparison.OrdinalIgnoreCase)
                ? Resolve(suffix.Groups[1].Value) : Resolve(period);
        }
        async Task Report(string view, string period, string category, string merchant, int limit, CancellationToken token)
        {
            answer = Requested(period) is { } dates ? await tools.Report(view, dates.Start, dates.End, category, merchant, limit, token) : SpendingTools.Clarify;
        }
        async Task Purchases(string period, string merchant, string item, int limit, CancellationToken token)
        {
            answer = Requested(period) is { } dates ? await tools.Report("items", dates.Start, dates.End, "", merchant, limit, token, item) : SpendingTools.Clarify;
        }
        async Task Compare(string period, string otherPeriod, string category, string merchant, CancellationToken token)
        {
            answer = Resolve(period) is { } first && Resolve(otherPeriod) is { } second ?
                await tools.Compare(first.Start, first.End, second.Start, second.End, category, merchant, token) : SpendingTools.Clarify;
        }
        async Task TopResults(int limit, CancellationToken token)
        {
            answer = await tools.TopResults(limit, null, token);
        }
        async Task Repeat(string period, CancellationToken token)
        {
            answer = tools.Memory.Filter is { } prior && Requested(period) is { } dates
                ? await tools.Report(prior.View, dates.Start, dates.End, prior.Category, prior.Merchant, prior.Limit, token, prior.Item)
                : SpendingTools.Clarify;
        }
        async Task Equivalent(CancellationToken token) => answer = await tools.Equivalent(token);
        async Task Budget(string rupees, string category, string merchant, CancellationToken token)
        {
            answer = decimal.TryParse(rupees, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var cap)
                ? await tools.Budget(cap, category, merchant, token) : SpendingTools.Clarify;
        }
        async Task Savings(string percent, string category, string merchant, string scope, CancellationToken token)
        {
            answer = decimal.TryParse(percent, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var rate)
                && scope is "previous" or "month" ? await tools.Savings(rate, category, merchant, scope == "previous", token) : SpendingTools.Clarify;
        }
        async Task Goal(string name, string price, string months, string saved, CancellationToken token)
        {
            var format = System.Globalization.CultureInfo.InvariantCulture;
            var number = System.Globalization.NumberStyles.AllowDecimalPoint;
            answer = decimal.TryParse(price, number, format, out var cost) && int.TryParse(months, out var term) && decimal.TryParse(saved, number, format, out var balance)
                ? await tools.Plan(name, cost, term, balance, token) : SpendingTools.Clarify;
        }
        void Receipt() => answer = tools.ReceiptDetails();
        void Coach() => coaching = true;
        bool requestedClarification = false;
        void Clarify()
        {
            requestedClarification = true;
            answer = SpendingTools.Clarify;
        }

        using var router = new SingleToolClient(new SarvamToolClient(client, settings.Models.ToolCalling)) { MaximumIterationsPerRequest = 2 };
        var agent = new ChatClientAgent(router, new ChatClientAgentOptions
        {
            UseProvidedChatClientAsIs = true,
            ChatOptions = new ChatOptions
            {
                Tools = [
                    AIFunctionFactory.Create(Budget, "budget", RupiqPrompts.Tools.Budget),
                    AIFunctionFactory.Create(Goal, "goal", RupiqPrompts.Tools.Goal),
                    AIFunctionFactory.Create(Savings, "savings", RupiqPrompts.Tools.Savings),
                    AIFunctionFactory.Create(TopResults, "top_results", RupiqPrompts.Tools.TopResults),
                    AIFunctionFactory.Create(Repeat, "repeat_period", RupiqPrompts.Tools.Repeat),
                    AIFunctionFactory.Create(Equivalent, "equivalent", RupiqPrompts.Tools.Equivalent),
                    AIFunctionFactory.Create(Purchases, "purchases", RupiqPrompts.Tools.Purchases),
                    AIFunctionFactory.Create(Report, "spending", RupiqPrompts.Tools.Report),
                    AIFunctionFactory.Create(Compare, "compare", RupiqPrompts.Tools.Compare),
                    AIFunctionFactory.Create(Receipt, "receipt", RupiqPrompts.Tools.Receipt),
                    AIFunctionFactory.Create(Coach, "coach", RupiqPrompts.Tools.Coach),
                    AIFunctionFactory.Create(Clarify, "clarify", RupiqPrompts.Tools.Clarify)
                ]
            }
        });
        var languageHint = request.Language != "en-IN" && ChatLanguages.All.TryGetValue(request.Language, out var name)
            && IsLatinText(request.Question) && originalQuestion == request.Question
            ? RupiqPrompts.Romanized(name)
            : "";
        var turns = new List<ChatMessage>
        {
            new(ChatRole.System, RupiqPrompts.Router(tools.Today, tools.HasReceipt, tools.Memory, languageHint))
        };
        foreach (var turn in request.History)
        {
            turns.Add(new(ChatRole.User, turn.Question));
            turns.Add(new(ChatRole.Assistant, turn.Answer));
        }
        turns.Add(new(ChatRole.User, request.Question));
        try
        {
            await agent.RunAsync(turns, cancellationToken: ct);
            // Retry an explicit clarification once, never an invalid or rejected tool call.
            if (requestedClarification && !SpendingPeriod.Suffix.IsMatch(request.Question.TrimEnd('.', '?', ' ')))
            {
                turns.Insert(1, new(ChatRole.System,
                    RupiqPrompts.Retry));
                await agent.RunAsync(turns, cancellationToken: ct);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or KeyNotFoundException)
        {
            answer = SpendingTools.Clarify;
        }

        if (!coaching)
        {
            if ((answer == null || answer == SpendingTools.Clarify) && tools.Style is { } style)
            {
                yield return tools.Say(style.Clarification);
                yield break;
            }
            yield return answer ?? SpendingTools.Clarify;
            yield break;
        }

        var categories = await tools.TopCategories(ct);
        var singleTip = System.Text.RegularExpressions.Regex.IsMatch(request.Question,
            @"\b(one|1|a single) (practical |quick |simple )?(saving |savings )?tip\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (singleTip)
        {
            categories = categories.Take(1).ToArray();
        }

        var messages = new[]
        {
            new { role = "system", content = RupiqPrompts.Coach(singleTip, tools.ReplyLanguage) },
            new { role = "user", content = JsonSerializer.Serialize(new { Question = tools.Style == null ? request.Question : originalQuestion ?? request.Question, topCategoriesThisMonth = categories, previousAdvice = request.History.TakeLast(2).Select(t => t.Answer).ToArray() }) }
        };
        using var post = new HttpRequestMessage(HttpMethod.Post, "v2/chat/completions")
        {
            Content = JsonContent.Create(new { model = settings.Models.Conversation, messages, stream = true, max_tokens = 640 })
        };
        using var response = await client.SendAsync(post, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line[5..].Trim();
            if (data == "[DONE]")
            {
                yield break;
            }

            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
            {
                continue;
            }

            if (choices[0].TryGetProperty("delta", out var delta) && delta.TryGetProperty("content", out var content)
                && content.ValueKind == JsonValueKind.String && content.GetString() is { Length: > 0 } chunk)
            {
                yield return tools.Style == null ? chunk : tools.Say(chunk);
            }
        }
        throw new IOException("The chat stream ended prematurely.");
    }
}
