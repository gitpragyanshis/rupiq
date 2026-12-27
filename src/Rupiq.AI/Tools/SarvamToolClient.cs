using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Rupiq.AI.Workflows;

// Only the conversation planner can request a batch. No model call writes a financial result.
internal sealed class SarvamToolClient(HttpClient http, string toolModel, bool allowReadBatch = false) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var functions = options!.Tools!.OfType<AIFunction>().ToArray();
        var payload = new
        {
            model = toolModel,
            messages = messages.Select(m => new { role = m.Role.Value, content = m.Text }),
            tools = functions.Select(f => new
            {
                type = "function",
                function = new
                {
                    name = f.Name,
                    description = f.Description,
                    parameters = f.JsonSchema
                }
            }),
            tool_choice = "required",
            temperature = 0,
            max_tokens = 2048
        };
        using var response = await http.PostAsJsonAsync("v2/chat/completions", payload, cancellationToken);
        response.EnsureSuccessStatusCode();
        var root = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() != 1)
        {
            throw new InvalidDataException();
        }

        var message = choices[0].GetProperty("message");
        if (!message.TryGetProperty("tool_calls", out var calls) || calls.ValueKind != JsonValueKind.Array || calls.GetArrayLength() < 1 || calls.GetArrayLength() > (allowReadBatch ? 5 : 1))
        {
            throw new InvalidDataException();
        }

        var content = calls.EnumerateArray().Select(call => ParseCall(call, functions)).ToArray();
        // 105B sometimes appends an empty clarification to a complete local read.
        // Never discard a real question, a cancellation, or a conflicting directive.
        if (content.Length > 1 && content[^1].Name == "next_turn" &&
            content[^1].Arguments is { } tail && tail["action"]?.ToString() == "ask" &&
            tail["detail"]?.ToString() == "" && content[..^1].All(c => ReadPlan.IsRead(c.Name) &&
                c.Arguments!["product"]?.ToString() == "" && c.Arguments["language"]?.ToString() == tail["language"]?.ToString()))
        {
            content = content[..^1];
        }
        if (content.Length > 1 && content.Any(c => !ReadPlan.IsRead(c.Name)))
        {
            throw new InvalidDataException();
        }
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, [.. content])) { FinishReason = ChatFinishReason.ToolCalls };
    }

    private static FunctionCallContent ParseCall(JsonElement call, AIFunction[] functions)
    {
        var function = call.GetProperty("function");
        var name = function.GetProperty("name").GetString();
        var tool = functions.SingleOrDefault(f => f.Name == name) ?? throw new InvalidDataException();
        var arguments = function.GetProperty("arguments");
        if (arguments.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException();
        }

        var args = JsonSerializer.Deserialize<Dictionary<string, object?>>(arguments.GetString()!)
            ?? throw new InvalidDataException();
        // Only these read tools can omit a date. Never guess a comparison period.
        if (name is "purchases" or "spending" && !args.ContainsKey("period"))
        {
            args["period"] = JsonSerializer.SerializeToElement("default");
        }
        var properties = tool.JsonSchema.GetProperty("properties");
        // All exposed parameters are required scalars. Reject extra fields (including user IDs).
        if (properties.EnumerateObject().Count() != args.Count)
        {
            throw new InvalidDataException();
        }

        foreach (var (key, value) in args)
        {
            if (!properties.TryGetProperty(key, out _) || value is not JsonElement element)
            {
                throw new InvalidDataException();
            }

            if (key == "limit" ? element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out _)
                               : element.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException();
            }
        }

        return new FunctionCallContent(call.GetProperty("id").GetString()!, tool.Name, args);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;
    public void Dispose()
    {
    } // The typed HTTP client is owned by DI.
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

// Stop after local invocation instead of paying for another completion to restate amounts.
internal sealed class SingleToolClient(IChatClient inner) : FunctionInvokingChatClient(inner)
{
    protected override async ValueTask<object?> InvokeFunctionAsync(FunctionInvocationContext context, CancellationToken ct)
    {
        context.Terminate = true;
        return await WorkflowTrace.Measure("tool." + context.Function.Name, async () => await base.InvokeFunctionAsync(context, ct));
    }
}
