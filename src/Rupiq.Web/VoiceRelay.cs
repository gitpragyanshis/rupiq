using System.Net.WebSockets;

internal static class VoiceRelay
{
    public static void MapVoiceRelay(this WebApplication app)
    {
        app.Map("/voice/turn", async (HttpContext context) =>
        {
            var request = context.Request;
            if (!context.WebSockets.IsWebSocketRequest ||
                !string.Equals(request.Headers.Origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = 403;
                return;
            }
            if (!Uri.TryCreate(app.Configuration["VoiceApi"], UriKind.Absolute, out var api) || api.Scheme != "https")
            {
                context.Response.StatusCode = 503;
                return;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(100));
            using var upstream = new ClientWebSocket();
            upstream.Options.SetRequestHeader("X-Rupiq-Client", "Blazor");
            var workspace = context.RequestServices.GetRequiredService<Rupiq.Web.Workspace>();
            if (workspace.Token is { } token)
            {
                upstream.Options.SetRequestHeader(Rupiq.Web.Workspace.Header, token);
            }
            else if (!workspace.GuestOnly)
            {
                upstream.Options.SetRequestHeader("X-Rupiq-Personal", workspace.PersonalKey);
            }
            var target = new UriBuilder(api) { Scheme = "wss", Path = "/api/chat/voice/turn" }.Uri;
            try
            {
                await upstream.ConnectAsync(target, timeout.Token);
                using var browser = await context.WebSockets.AcceptWebSocketAsync();
                var input = Relay(browser, upstream, timeout.Token);
                var output = Relay(upstream, browser, timeout.Token);
                await Task.WhenAny(input, output);
                // Give the opposite direction time to relay the closing handshake.
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                await Task.WhenAll(input, output);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
            {
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = 503;
                }
            }
        });
    }

    private static async Task Relay(WebSocket source, WebSocket destination, CancellationToken ct)
    {
        var buffer = new byte[16384];
        while (true)
        {
            var frame = await source.ReceiveAsync(buffer.AsMemory(), ct);
            if (frame.MessageType == WebSocketMessageType.Close)
            {
                await destination.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", ct);
                return;
            }
            await destination.SendAsync(buffer.AsMemory(0, frame.Count), frame.MessageType, frame.EndOfMessage, ct);
        }
    }
}
