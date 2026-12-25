using Azure.Storage.Blobs;
using Rupiq.AI.Workflows;
using Rupiq.Contracts.Bills;
using Rupiq.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rupiq.Infrastructure.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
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

builder.Services.AddSingleton(new Ledger(builder.Configuration.GetValue<bool>("SeedSampleData")));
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
if (builder.Configuration.GetValue<bool>("SeedSampleData"))
{
    var limits = builder.Configuration.GetSection("Sarvam:DemoLimits").Get<DemoLimits>() ?? new DemoLimits();
    builder.Services.AddSingleton(limits);
    builder.Services.AddSingleton<DemoBudget>();
    builder.Services.AddTransient<DemoUsageHandler>();
    sarvam.AddHttpMessageHandler<DemoUsageHandler>();
}
sarvam.AddTypedClient<SpendingChat>();
sarvam.AddTypedClient<LanguageService>();
sarvam.AddTypedClient<IBillIngestionWorkflow, SarvamBills>();
if (builder.Configuration.GetValue<bool>("Sarvam:EnableClefPreScan"))
{
    sarvam.AddTypedClient<IReceiptScreening, ClefScreening>();
}
else
{
    builder.Services.AddSingleton<IReceiptScreening, DirectScan>();
}

builder.Services.AddHostedService<BillWorker>();

var app = builder.Build();
app.MapHealthChecks("/health");
app.MapExpenses();
app.MapBills();
if (app.Services.GetRequiredService<Ledger>().Sample)
{
    app.MapGet("/api/demo/documents", (HttpContext context, IBillIngestionWorkflow scanner) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        return new DemoBatch(scanner.IsConfigured, DemoDocuments.Create(DateOnly.FromDateTime(DateTime.Today)));
    });
}

app.UseWebSockets();
app.MapChat();
app.MapLiveVoice();
app.Run();
