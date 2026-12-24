# Rupiq

A mobile-first savings coach built with Blazor and Fluent UI. The Blazor dashboard reads and saves INR expenses through the API in PostgreSQL. The bill picker shows the filename only. The API hosts a health endpoint and a local Orleans silo. Bill processing, voice, retrieval and Sarvam calls are still to be implemented.

## Run locally

From the repository root, use GNU Make and a POSIX shell (Git Bash on Windows).

```sh
make doctor
make setup
make demo
```

1. `make doctor` checks the .NET 10 SDK, trusted development HTTPS certificate, Aspire CLI 17 and a reachable Docker or Podman runtime. It prints suggested fixes without installing anything.
2. Skip `make setup` if everything passes. Otherwise, it prompts before each installation or certificate trust change. Press Enter to skip a command. Package managers may request administrator access. Start your container runtime yourself, reopen the terminal if PATH changed, and rerun `make doctor`.
3. Use `make demo` for sample data or `make run` for personal data. Both check prerequisites first and stop on failure. Open the **web** endpoint in the Aspire dashboard. The first run downloads container images. Stop with Ctrl+C before switching profiles.

Setup suggests Homebrew on macOS, apt or dnf on Linux, and WinGet on Windows. Package availability depends on your configured repositories. For manual setup, see the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), [Aspire CLI](https://aspire.dev/get-started/install-cli/) and [Docker](https://docs.docker.com/get-started/get-docker/) guides. If you already have another Aspire version, review the suggested command before changing it.

Without Make, run `aspire run` after installing the prerequisites. This skips the Makefile checks.

No API key is needed for the scaffold. For future Sarvam integration, copy `src/Rupiq.Api/appsettings.example.json` to `src/Rupiq.Api/appsettings.json` if it doesn't already exist. Keep the example free of secrets.

## Make shortcuts

| Command | Purpose |
| --- | --- |
| `make` | Show all available commands |
| `make run` | Start with personal data |
| `make demo` | Start with sample data |
| `make build` | Build the solution |
| `make test` | Run tests |
| `make migration NAME=AddGoals` | Generate an EF migration |
| `make doctor` | Check prerequisites and suggest fixes |
| `make setup` | Interactively install missing prerequisites |

## Expense profiles

By default, `aspire run` starts with a personal ledger. The first saved expense creates the personal profile. The five categories are always available.

To opt into a separate demo profile on macOS or Linux, stop the stack and run:

```sh
SeedSampleData=true aspire run
```

The seeder imports 84 sample expenses from October through December 2026 once. Subsequent demo runs reuse the same profile, including any manual entries. Restart without the flag to return to the personal ledger. Switching profiles never deletes data.

These are local profiles without authentication. Anyone with access to the running app or API can read and add expenses in the active profile.

## Solution

- **AppHost** starts PostgreSQL with pgvector, Redis, Azurite, the API and the web app. Aspire supplies the connection strings named `rupiq`, `cache` and `bills`.
- **Web** hosts Interactive Server Blazor. **Api** hosts the local Orleans silo. Both use **ServiceDefaults** for discovery, telemetry and `/health`.
- **Core** contains the business entities in `Entities/` and enums in `Enums/`. EF Core maps those same classes through `Rupiq.Infrastructure/Data/Configurations/`. **Contracts** defines the request and response types shared by the API and web app.
- **Grains** defines the bill grain interface. **AI** holds the extraction contract and Microsoft Agent Framework packages. **Infrastructure** contains the EF Core context. Durable grain storage is still pending.
- Run `dotnet build` and `dotnet test` from the repository root.

## Expense amounts

Enter rupees in the dashboard. The API uses integer paise in `amountMinor`, and PostgreSQL stores them in `expenses.amount_minor` as `bigint`. For example, ₹125.25 is `12525`. Requests using the old `amount` field must switch to `amountMinor`. The seeder migrates existing amounts automatically on startup.

## Database setup

Aspire runs **Rupiq.Seeder** once PostgreSQL is ready. It applies pending EF Core migrations and exits. The API waits for exit code 0. A finished seeder is expected in the dashboard.

The migrations enable pgvector, create `users`, `bills`, `categories` and `expenses`, and insert five shared expense categories. Use lowercase snake_case for PostgreSQL identifiers, including explicit SQL constraints. EF tracks applied migrations in `ef_migrations_history`. The database volume persists between runs.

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

## Local secret checks

Install Gitleaks (e.g. `brew install gitleaks` on macOS), then run
`git config --local core.hooksPath .githooks` in each clone.
The pre-push hook checks outgoing commits for local settings files and
scans them with Gitleaks. New branches may trigger a full history scan.
Pushes are blocked if the scan fails. Local hooks can be bypassed.
