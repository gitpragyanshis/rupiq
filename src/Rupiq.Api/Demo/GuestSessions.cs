using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Rupiq.Core;
using Rupiq.Infrastructure.Data;
using Rupiq.Infrastructure.Storage;

internal static class GuestSessions
{
    const string Header = "X-Rupiq-Guest";

    // Never accept a ledger id from the caller. Only the random bearer token can open a workspace.
    static Guid Key(string token) => new(SHA256.HashData(Convert.FromHexString(token)).AsSpan(0, 16));

    internal static bool IsPersonalRequest(HttpRequest request, string? personalKey) =>
        !request.Headers.ContainsKey(Header) && !request.Path.StartsWithSegments("/api/demo") &&
        !string.IsNullOrEmpty(personalKey) && request.Headers["X-Rupiq-Personal"] == personalKey;

    public static void UseGuests(this WebApplication app)
    {
        var personalKey = app.Configuration.GetValue("GuestOnly", true) ? null : app.Configuration["PersonalWorkspaceKey"];
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api"))
            {
                await next();
                return;
            }
            context.Response.Headers.CacheControl = "no-store";
            var request = context.Request;
            if (IsPersonalRequest(request, personalKey))
            {
                await next();
                return;
            }
            var db = context.RequestServices.GetRequiredService<RupiqDbContext>();
            var ct = context.RequestAborted;
            var token = context.Request.Headers[Header].ToString();
            var id = token.Length == 64 && token.All(Uri.IsHexDigit) ? Key(token) : Guid.Empty;
            var active = id != Guid.Empty && await db.Users.AnyAsync(u => u.Id == id && u.GuestExpiresAt > DateTimeOffset.UtcNow, ct);
            if (context.Request.Path == "/api/demo/session" && HttpMethods.IsPost(context.Request.Method))
            {
                if (!active)
                {
                    token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                    var guest = new User
                    {
                        Id = Key(token),
                        DisplayName = "Guest",
                        GuestExpiresAt = DateTimeOffset.UtcNow.AddHours(24)
                    };
                    db.Users.Add(guest);
                    await db.SaveChangesAsync(ct);
                }
                await context.Response.WriteAsync(token, ct);
                return;
            }
            if (!active)
            {
                context.Response.StatusCode = 401;
                return;
            }
            context.RequestServices.GetRequiredService<Ledger>().GuestId = id;
            await next();
        });
        app.MapPost("/api/demo/reset", async (Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
        {
            await db.Users.Where(u => u.Id == ledger.Id && u.GuestExpiresAt != null)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.GuestExpiresAt, DateTimeOffset.UtcNow), ct);
            return Results.NoContent();
        });
    }
}

internal sealed class GuestCleanup(IDbContextFactory<RupiqDbContext> factory, ReceiptStore store,
    IGrainFactory grains, ILogger<GuestCleanup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                var expired = await db.Users.Where(u => u.GuestExpiresAt <= DateTimeOffset.UtcNow)
                    .OrderBy(u => u.GuestExpiresAt).Select(u => u.Id).Take(100).ToListAsync(ct);
                foreach (var id in expired)
                {
                    await using var tx = await db.Database.BeginTransactionAsync(ct);
                    await Ledger.LockAsync(db, id, ct);
                    foreach (var bill in await db.Bills.AsNoTracking().Where(b => b.UserId == id).ToArrayAsync(ct))
                    {
                        await store.DeleteAsync(bill, ct);
                    }
                    await db.Users.Where(u => u.Id == id && u.GuestExpiresAt <= DateTimeOffset.UtcNow).ExecuteDeleteAsync(ct);
                    await tx.CommitAsync(ct);
                }
                // Find idle threads even after a silo restart. The grain rechecks the deadline
                // and any active turn before clearing its own state through the provider.
                var idle = await db.Database.SqlQueryRaw<string>("""
                    SELECT grainidextensionstring AS "Value" FROM orleans.orleansstorage
                    WHERE serviceid = 'rupiq' AND graintypestring = 'conversation'
                      AND grainidextensionstring LIKE 'conversation:%' AND payloadbinary IS NOT NULL
                      AND modifiedon <= now() - interval '30 minutes'
                    ORDER BY modifiedon LIMIT 100
                    """).ToListAsync(ct);
                foreach (var key in idle)
                {
                    await grains.GetGrain<Rupiq.Grains.Conversations.IConversationGrain>(key).Expire().WaitAsync(ct);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Guest cleanup will retry after {Error}", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
