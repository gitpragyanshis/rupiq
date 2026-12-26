using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;

namespace Rupiq.Web;

// Scoped to a Blazor circuit. Never put guest headers on pooled HTTP handlers.
public sealed class Workspace(IHttpClientFactory factory)
{
    public const string Header = "X-Rupiq-Guest";
    public string? Token
    {
        get; set;
    }
    public HttpClient CreateClient()
    {
        var client = factory.CreateClient("api");
        if (Token is not null)
        {
            client.DefaultRequestHeaders.Add(Header, Token);
        }
        return client;
    }

    public static void Configure(WebApplication app)
    {
        const string cookie = "rupiq.guest";
        var protector = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(cookie);
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (request.Path == "/" || request.Path == "/voice/turn")
            {
                var workspace = context.RequestServices.GetRequiredService<Workspace>();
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
                if (request.Path == "/" && HttpMethods.IsGet(request.Method))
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
            }
            await next();
        });
    }
}
