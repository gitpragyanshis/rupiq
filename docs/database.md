# Storage and migrations

[← Rupiq](../README.md) · [Documentation](README.md)

## Expense amounts

Enter rupees in the dashboard. The API uses integer paise in `amountMinor`, and PostgreSQL stores them in `expenses.amount_minor` as `bigint`. For example, ₹125.25 is `12525`. Requests using the old `amount` field must switch to `amountMinor`. The seeder migrates existing amounts automatically on startup.

## Database setup

PostgreSQL defaults to port 5432. If occupied, set `PostgreSQL` → `Port` to an available port such as 5433 in `src/Rupiq.AppHost/appsettings.json`.

Aspire runs **Rupiq.Seeder** once PostgreSQL is ready. It applies pending EF Core migrations and exits. The API waits for exit code 0. A finished seeder is expected in the dashboard.

The migrations enable pgvector, create `users`, `bills`, `categories`, `expenses`, `inbox_emails` and `transaction_sources`, and insert five shared expense categories. Use lowercase snake_case for PostgreSQL identifiers, including explicit SQL constraints. EF tracks applied migrations in `ef_migrations_history`. The database volume persists between runs.

### Orleans grain storage

The API uses localhost clustering and the named `Postgres` ADO.NET grain storage provider with service ID `rupiq`. The provider uses the Aspire `rupiq` connection with a separate `orleans` search path. AppHost waits for the Seeder to apply `InstallOrleansStorage` before starting the silo. No manual SQL setup is needed for fresh or existing Rupiq volumes. Reserve the `orleans` schema for this migration.

The migration embeds the official Orleans 10.4.2 [main](https://github.com/dotnet/orleans/blob/v10.4.2/src/AdoNet/Shared/PostgreSQL-Main.sql) and [persistence](https://github.com/dotnet/orleans/blob/v10.4.2/src/AdoNet/Orleans.Persistence.AdoNet/PostgreSQL-Persistence.sql) scripts. They create `orleans.orleansquery`, `orleans.orleansstorage` and the `orleans.writetostorage` function. Keep these versioned scripts unchanged. When upgrading Orleans, check for schema changes and add a new migration if needed.

For new stateful grains, inject `[PersistentState("memory", "Postgres")] IPersistentState<UserMemoryState> memory` and call `await memory.WriteStateAsync()` after updates. Use the user ID as the grain key for user-specific state. Existing bill processing continues to use EF Core. Chat history still lasts for the interactive session.

### Creating migrations

After changing the model, generate and review a migration from the repository root, replacing MigrationName with a descriptive name.

```sh
dotnet tool restore
dotnet ef migrations add MigrationName --project src/Rupiq.Infrastructure --startup-project src/Rupiq.Seeder --output-dir Data/Migrations
```

Commit the migration and updated snapshot together. The next `aspire run` applies the changes.

## Audit fields and metadata

Users, categories, bills and expenses share `AuditedEntity`. PostgreSQL sets `created_at`, `created_by`, `updated_at` and `updated_by` on insert. Update triggers preserve creation fields and refresh the last writer and timestamp. These fields show the latest change only. Rows that predate the migration receive the migration timestamp and `system`.

Call `await db.SetAuditActorAsync(actor, ct)` inside the write transaction before saving. Use a server-selected actor such as `profile:<uuid>` or `seeder`. Unattributed writes default to `system`. Profile IDs currently identify local ledgers, not authenticated people. When adding an audited table, configure it in the context and attach the `stamp_update` trigger in its migration.

Use nullable `metadata` (jsonb) for optional attributes such as import source, extraction confidence or document page. Keep amounts, dates and identifiers in typed columns. Avoid storing raw emails or credentials in metadata.
