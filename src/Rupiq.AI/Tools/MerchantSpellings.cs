using Microsoft.Extensions.AI;
using System.Text.Json;

namespace Rupiq.AI.Workflows;

// Only the requested name crosses the API boundary. No ledger names or amounts.
internal static class MerchantSpellings
{
    public static async Task<string[]> Get(HttpClient client, string model, string merchant, CancellationToken ct)
    {
        if (client.BaseAddress != SarvamBills.Endpoint || !client.DefaultRequestHeaders.Contains("api-subscription-key"))
        {
            return [];
        }
        try
        {
            using var router = new SarvamToolClient(client, model);
            var options = new ChatOptions
            {
                Tools = [AIFunctionFactory.Create((string names) => names, "spellings",
                RupiqPrompts.SpellingsTool)]
            };
            var result = await WorkflowTrace.Measure("tool.spellings", () => router.GetResponseAsync([
                new(ChatRole.System, RupiqPrompts.Spellings),
                new(ChatRole.User, merchant)], options, ct));
            var call = result.Messages.Single().Contents.OfType<FunctionCallContent>().Single();
            return call.Arguments!["names"]!.ToString()!.Split('|', StringSplitOptions.TrimEntries)
                .Where(x => x.Length is > 1 and <= 60).Take(30).ToArray();
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or InvalidDataException or JsonException or KeyNotFoundException or TaskCanceledException)
        {
            return [];
        }
    }
}
