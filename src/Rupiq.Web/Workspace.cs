using Microsoft.AspNetCore.DataProtection;
using Rupiq.Contracts;
using System.Security.Cryptography;

namespace Rupiq.Web;

// Scoped to a Blazor circuit. Never put guest headers on pooled HTTP handlers.
public sealed class Workspace(IHttpClientFactory factory, IConfiguration configuration)
{
    public const string Header = "X-Rupiq-Guest";
    public string? Token
    {
        get; set;
    }
    public bool GuestOnly { get; set; } = true;
    public string PersonalKey => configuration["PersonalWorkspaceKey"]
        ?? throw new InvalidOperationException("Start Rupiq through Aspire.");

    public HttpClient CreateClient()
    {
        var client = factory.CreateClient("api");
        if (Token is not null)
        {
            client.DefaultRequestHeaders.Add(Header, Token);
        }
        else if (!GuestOnly)
        {
            client.DefaultRequestHeaders.Add("X-Rupiq-Personal", PersonalKey);
        }
        return client;
    }

    private static bool IsShared(HttpRequest request) =>
        request.Headers.ContainsKey("CF-Ray") ||
        request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]") ||
        request.HttpContext.Connection.RemoteIpAddress is not { } address ||
        !System.Net.IPAddress.IsLoopback(address);

    public static void Configure(WebApplication app)
    {
        var guestOnly = app.Configuration.GetValue("GuestOnly", true);
        const string cookie = "rupiq.guest";
        var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(cookie);
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            bool generate = request.Path.StartsWithSegments("/simulation") && HttpMethods.IsPost(request.Method);
            if (generate && (request.Headers["X-Rupiq-Client"] != "Blazor" || !request.HasJsonContentType()))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            if (generate || request.Path == "/" || request.Path == "/voice/turn")
            {
                var workspace = context.RequestServices.GetRequiredService<Workspace>();
                bool shared = guestOnly || IsShared(request);
                if (!generate && !shared && request.Query["sample"] != "1")
                {
                    workspace.GuestOnly = false;
                    context.Response.Headers.CacheControl = "private, no-store";
                    await next();
                    return;
                }
                if (request.Cookies[cookie] is { } value)
                {
                    try
                    {
                        workspace.Token = protector.Unprotect(value);
                    }
                    catch (CryptographicException)
                    {
                        // Missing or rotated protection keys start a fresh workspace.
                    }
                }
                if (request.Path == "/voice/turn" && workspace.Token is null)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
                if ((generate && request.Path != "/simulation/reset") || (request.Path == "/" && HttpMethods.IsGet(request.Method)))
                {
                    context.Response.Headers.CacheControl = "private, no-store";
                    using var client = workspace.CreateClient();
                    using var response = await client.PostAsync("api/demo/session", null, context.RequestAborted);
                    response.EnsureSuccessStatusCode();
                    var token = await response.Content.ReadAsStringAsync(context.RequestAborted);
                    if (token != workspace.Token)
                    {
                        context.Response.Cookies.Append(cookie, protector.Protect(token), new CookieOptions
                        {
                            Secure = request.IsHttps,
                            HttpOnly = true,
                            SameSite = SameSiteMode.Lax,
                            MaxAge = TimeSpan.FromHours(24),
                            Path = "/"
                        });
                        workspace.Token = token;
                    }
                }
                workspace.GuestOnly = shared;
            }
            await next();
        });

        app.MapPost("/simulation/{kind:regex(^(inbox|coupons)$)}", async Task<IResult> (string kind, int count, Workspace workspace, CancellationToken ct) =>
        {
            if (workspace.Token is null || count is < 1 or > 100)
            {
                return Results.BadRequest();
            }
            using var client = workspace.CreateClient();
            using var response = await client.PostAsync($"api/demo/{kind}?count={count}", null, ct);
            return Results.StatusCode((int)response.StatusCode);
        });
        app.MapPost("/simulation/reset", async Task<IResult> (Workspace workspace, HttpContext context, CancellationToken ct) =>
        {
            if (workspace.Token is not null)
            {
                using var client = workspace.CreateClient();
                using var response = await client.PostAsync("api/demo/reset", null, ct);
                if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized)
                {
                    response.EnsureSuccessStatusCode();
                }
            }
            context.Response.Cookies.Delete(cookie, new CookieOptions { Path = "/" });
            return Results.NoContent();
        });
        app.MapPost("/simulation/history", async Task<IResult> (HistoryRequest request, Workspace workspace, CancellationToken ct) =>
        {
            if (workspace.Token is null || !request.IsValid())
            {
                return Results.BadRequest();
            }
            using var client = workspace.CreateClient();
            using var response = await client.PostAsJsonAsync("api/demo/history", request, ct);
            return Results.StatusCode((int)response.StatusCode);
        });
    }
}
