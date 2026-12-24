using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var database = builder.AddPostgres("postgres")
    .WithImage("pgvector/pgvector", "pg17")
    .WithDataVolume()
    .AddDatabase("rupiq");
var cache = builder.AddRedis("cache");
var blobs = builder.AddAzureStorage("storage")
    .RunAsEmulator(storage => storage.WithDataVolume())
    .AddBlobs("bills");

var api = builder.AddDotnetProject("api", "../Rupiq.Api/Rupiq.Api.csproj")
    .WithReference(database).WaitFor(database)
    .WithReference(cache).WaitFor(cache)
    .WithReference(blobs).WaitFor(blobs)
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Rupiq.Web/Rupiq.Web.csproj")
    .WithReference(api).WaitFor(api)
    .WithHttpHealthCheck("/health");

builder.Build().Run();
