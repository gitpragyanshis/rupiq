using Rupiq.Contracts;
using Azure.Storage.Blobs;
using Rupiq.AI.Workflows;
using Rupiq.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rupiq.Infrastructure.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
if (!builder.Configuration.GetSection("Shopping").Exists())
{
    builder.Configuration.AddJsonFile("shopping.json", optional: false, reloadOnChange: false);
}
ShoppingLocation.Configure(builder.Configuration.GetSection("Shopping"));
var connection = builder.Configuration.GetConnectionString("rupiq")
    ?? throw new InvalidOperationException("Start via Aspire or set ConnectionStrings__rupiq.");
var storage = new NpgsqlConnectionStringBuilder(connection) { SearchPath = "orleans" };
builder.Host.UseOrleans(silo => silo
    .UseLocalhostClustering(serviceId: "rupiq")
    .AddAdoNetGrainStorage("Postgres", options =>
    {
        options.Invariant = "Npgsql";
        options.ConnectionString = storage.ConnectionString;
    }));
builder.Services.AddDbContextFactory<RupiqDbContext>(options =>
    options.UseNpgsql(connection, pg => pg.UseVector()));

builder.Services.AddMemoryCache();
builder.Services.AddSingleton<IConversationStore, ConversationStore>();
builder.Services.AddScoped<Ledger>();
builder.Services.AddHostedService<GuestCleanup>();
var inbox = builder.Configuration.GetSection("Demo:Inbox").Get<InboxSettings>() ?? new InboxSettings();
inbox.Validate();
builder.Services.AddSingleton(inbox);
builder.Services.AddSingleton<IInboxSource, SimulatedInbox>();
builder.Services.AddHostedService<InboxWorker>();
builder.Services.AddSingleton(_ => new BlobServiceClient(builder.Configuration.GetConnectionString("bills"),
    new BlobClientOptions(BlobClientOptions.ServiceVersion.V2023_11_03)));
builder.Services.AddSingleton<ReceiptStore>();
var thresholds = builder.Configuration.GetSection("Sarvam:ConfidenceThresholds")
    .Get<ConfidenceThresholds>() ?? new ConfidenceThresholds();
thresholds.Validate();
builder.Services.AddSingleton(thresholds);
builder.Services.AddSingleton(new SarvamSettings(
    builder.Configuration.GetSection("Sarvam:Models").Get<SarvamModels>(o => o.ErrorOnUnknownConfiguration = true),
    builder.Configuration.GetSection("Sarvam:Voices").Get<Dictionary<string, string>>()));

var sarvam = builder.Services.AddHttpClient("Sarvam", http =>
{
    http.BaseAddress = SarvamBills.Endpoint;
    if (builder.Configuration["Sarvam:ApiKey"]?.Trim() is { Length: > 0 } key)
    {
        http.DefaultRequestHeaders.Add("api-subscription-key", key);
    }
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false,
    // Document AI may return compressed JSON even without an Accept-Encoding header.
    AutomaticDecompression = System.Net.DecompressionMethods.All
});
sarvam.AddTypedClient<InboxClassifier>();
sarvam.AddTypedClient<StatementScanner>();
builder.Services.AddTransient<Rupiq.Grains.Bills.IEmailProcessor, EmailProcessor>();
sarvam.AddTypedClient<SpendingChat>();
sarvam.AddTypedClient<ConversationPlanner>();
builder.Services.AddScoped<ConversationFlow>();
sarvam.AddTypedClient<ShoppingIntentResolver>();
sarvam.AddTypedClient<LanguageService>();
sarvam.AddTypedClient<ExpenseDrafts>();
sarvam.AddTypedClient<IBillIngestionWorkflow, SarvamBills>();
if (builder.Configuration.GetValue<bool>("Sarvam:EnableClefPreScan"))
{
    sarvam.AddTypedClient<IReceiptScreening, ClefScreening>();
}
else
{
    builder.Services.AddSingleton<IReceiptScreening, DirectScan>();
}

builder.Services.AddSingleton<IMerchantBrowser, MerchantBrowser>();
builder.Services.AddHttpClient<DealFinder>(client =>
{
    client.BaseAddress = new Uri("https://chat.sarvamclaw.sarvam.ai/");
    if (builder.Configuration["Sarvam:ApiKey"]?.Trim() is { Length: > 0 } key)
    {
        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
    }
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

builder.Services.AddHostedService<BillWorker>();

var app = builder.Build();
app.MapHealthChecks("/health");
app.MapExpenses();
app.MapBills();
app.UseGuests();
app.MapGet("/api/shopping/location", () => Results.Text(ShoppingLocation.Current.Label));
app.MapInbox();
app.MapCoupons();
app.MapWishlist();
app.MapPost("/api/demo/history", async Task<IResult> (HistoryRequest request, Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
{
    if (!request.IsValid())
    {
        return Results.BadRequest();
    }
    await ReplaceHistory(ledger, db, request, ct);
    return Results.NoContent();
});
app.MapDelete("/api/demo/history", async (Ledger ledger, RupiqDbContext db, CancellationToken ct) =>
{
    await ReplaceHistory(ledger, db, null, ct);
    return Results.NoContent();
});

static async Task ReplaceHistory(Ledger ledger, RupiqDbContext db, HistoryRequest? request, CancellationToken ct)
{
    await using var tx = await db.Database.BeginTransactionAsync(ct);
    await Ledger.LockAsync(db, ledger.Id, ct);
    await db.SetAuditActorAsync("history-generator", ct);
    await db.Expenses.Where(e => e.UserId == ledger.Id && e.CreatedBy == "history-generator" &&
        e.BillId == null && !db.TransactionSources.Any(s => s.ExpenseId == e.Id)).ExecuteDeleteAsync(ct);
    if (request != null)
    {
        db.Expenses.AddRange(SampleHistory.Generate(ledger.Id, DateOnly.FromDateTime(DateTime.Today), request));
        await db.SaveChangesAsync(ct);
    }
    await tx.CommitAsync(ct);
}

app.UseWebSockets();
app.MapChat();
app.MapLiveVoice();
app.Run();
