using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Rupiq.Infrastructure.Data;

var builder = Host.CreateApplicationBuilder(args);
var connection = builder.Configuration.GetConnectionString("rupiq")
    ?? throw new InvalidOperationException("Start via Aspire or set ConnectionStrings__rupiq.");

await using var db = new RupiqDbContext(new DbContextOptionsBuilder<RupiqDbContext>()
    .UseNpgsql(connection, pg => pg.UseVector())
    .Options);

Console.WriteLine("Applying pending Rupiq migrations...");
// EF reads its history before applying migrations. Upgrade the legacy names first.
if (await db.Database.CanConnectAsync())
{
    await db.Database.ExecuteSqlRawAsync("""
        DO $$
        BEGIN
            PERFORM pg_advisory_xact_lock(hashtext('rupiq.history.rename'));
            IF to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN
                ALTER TABLE public."__EFMigrationsHistory" RENAME TO ef_migrations_history;
                ALTER TABLE public.ef_migrations_history RENAME COLUMN "MigrationId" TO migration_id;
                ALTER TABLE public.ef_migrations_history RENAME COLUMN "ProductVersion" TO product_version;
                ALTER TABLE public.ef_migrations_history RENAME CONSTRAINT "PK___EFMigrationsHistory" TO pk_ef_migrations_history;
            END IF;
        END $$;
        """);
}

await db.Database.MigrateAsync();
Console.WriteLine("Rupiq schema is up to date.");

if (builder.Configuration.GetValue<bool>("SeedSampleData"))
{
    await SampleExpenses.SeedAsync(db);
}