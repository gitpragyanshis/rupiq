using Microsoft.Extensions.Configuration;
using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);
var personalKey = builder.AddParameter("personal-workspace-key",
    Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)), secret: true);

// Keep the same local credentials when Aspire reuses the PostgreSQL volume.
var password = builder.ExecutionContext.IsRunMode &&
               !string.IsNullOrEmpty(builder.Configuration["Parameters:rupiq-db-password"])
    ? builder.AddParameter("rupiq-db-password", secret: true)
    : null;
var port = builder.Configuration.GetValue("PostgreSQL:Port", 5432);
var database = builder.AddPostgres("postgres", password: password, port: port)
    .WithImage("pgvector/pgvector", "pg17")
    .WithDataVolume()
    .AddDatabase("rupiq");
var blobs = builder.AddAzureStorage("storage")
    .RunAsEmulator(storage => storage.WithDataVolume())
    .AddBlobs("bills");

// Migrations install both the ledger schema and Orleans PostgreSQL storage before silo startup.
var seeder = builder.AddDotnetProject("seeder", "../Rupiq.Seeder/Rupiq.Seeder.csproj")
    .WithReference(database).WaitFor(database);

var api = builder.AddDotnetProject("api", "../Rupiq.Api/Rupiq.Api.csproj")
    .WithEnvironment("PersonalWorkspaceKey", personalKey)
    .WaitForCompletion(seeder)
    .WithReference(database).WaitFor(database)
    .WithReference(blobs).WaitFor(blobs)
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Rupiq.Web/Rupiq.Web.csproj")
    .WithEnvironment("PersonalWorkspaceKey", personalKey)
    .WithEnvironment("VoiceApi", api.GetEndpoint("https"))
    .WithReference(api).WaitFor(api)
    .WithHttpHealthCheck("/health");

builder.Build().Run();
