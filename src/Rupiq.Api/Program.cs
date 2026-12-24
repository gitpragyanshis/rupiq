using Azure.Storage.Blobs;
using Rupiq.AI.Workflows;
using Rupiq.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Rupiq.Infrastructure.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Host.UseOrleans(silo => silo.UseLocalhostClustering());
builder.Services.AddDbContextFactory<RupiqDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("rupiq"), pg => pg.UseVector()));

builder.Services.AddSingleton(new Ledger(builder.Configuration.GetValue<bool>("SeedSampleData")));
builder.Services.AddSingleton(_ => new BlobServiceClient(builder.Configuration.GetConnectionString("bills"),
    new BlobClientOptions(BlobClientOptions.ServiceVersion.V2023_11_03)));
builder.Services.AddSingleton<ReceiptStore>();
var thresholds = builder.Configuration.GetSection("Sarvam:ConfidenceThresholds")
    .Get<ConfidenceThresholds>() ?? new ConfidenceThresholds();
thresholds.Validate();
builder.Services.AddSingleton(thresholds);

var sarvam = builder.Services.AddHttpClient("Sarvam", http =>
{
    http.BaseAddress = SarvamBills.Endpoint;
    if (builder.Configuration["Sarvam:ApiKey"]?.Trim() is { Length: > 0 } key)
        http.DefaultRequestHeaders.Add("api-subscription-key", key);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
sarvam.AddTypedClient<IBillIngestionWorkflow, SarvamBills>();
if (builder.Configuration.GetValue<bool>("Sarvam:EnableClefPreScan"))
    sarvam.AddTypedClient<IReceiptScreening, ClefScreening>();
else
    builder.Services.AddSingleton<IReceiptScreening, DirectScan>();
builder.Services.AddHostedService<BillWorker>();

var app = builder.Build();
app.MapHealthChecks("/health");
app.MapExpenses();
app.MapBills();
app.Run();
