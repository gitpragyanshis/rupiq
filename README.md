# Rupiq

A mobile-first savings coach built with Blazor and Fluent UI. The Blazor dashboard reads and saves INR expenses through the API in PostgreSQL. Upload printed or handwritten bills, review the suggested details and confirm an expense.

## Chat

Open **Ask Rupiq** to type a question or attach one optional JPG, PNG or PDF. Press Enter to send or Shift+Enter for a new line. A receipt requires review and confirmation before saving. Chat history lasts for the current interactive session and clears on reload.

### Spending questions

Common questions work without a key. Try “What was my biggest purchase?” followed by “What about last month?” or “How much did I spend on dining in November?” The API uses the server calendar and includes both ends of a date range. Only saved expenses count. A selected receipt is shown separately until confirmed.

For other questions, set `Sarvam.ApiKey` in the API settings. Microsoft Agent Framework uses [Sarvam 105B tool calling](https://docs.sarvam.ai/api/token-factory/chat-completions) to select a single read-only operation. Try “Compare my grocery spending in October and November”, “Show my five biggest purchases this year” or “Which merchants do I visit most often?” Recurring merchants means purchases in at least two distinct months, which can include ordinary repeat purchases.

The API binds queries to the active personal or demo user ID. It checks receipt ownership independently. The browser and model cannot choose the user ID. Local .NET code filters and ranks expenses, sums integer paise, compares periods and formats INR. A financial tool returns its answer directly. The model receives the question, up to six previous exchanges (which can contain amounts), the date and whether a receipt is selected. Qualitative coaching uses a separate streaming Sarvam 105B Conversations call with the question and up to three top category names. A chat question sent during scanning waits in the current session until receipt details are available.

Keep this deployment local. The active ledger is shared by everyone connected to the instance until login-based user identity is implemented.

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

## AI provider policy

By default Rupiq uses only Sarvam's own models through official Sarvam APIs and the hackathon products listed in [AGENTS.md](AGENTS.md). This applies to all current and future AI features. External inference gateways are excluded. The sole third-party exception is optional Clef receipt screening through Sarvam. If Sarvam is unavailable, receipts support manual entry.

## Receipt processing

1. Copy `src/Rupiq.Api/appsettings.example.json` to `src/Rupiq.Api/appsettings.json` if the local file is missing. Set `Sarvam.ApiKey` inside the existing JSON object and restart the stack. Keep the key in the ignored file. Without a key, choose manual entry after uploading.
2. Open **Chat** or **Ask Rupiq**. Attachments are optional. Drop or select a JPEG, PNG or unlocked PDF (10 MB maximum, up to five pages). On mobile, you can also take a photo. For handwritten slips, include all four corners, select handwriting and optionally choose the language. Review the attachment and press **Send**.
3. After local file validation and duplicate checks, by default each new upload automatically goes to [Sarvam Document AI](https://docs.sarvam.ai/doc-ai/extract/configuration) when a key is configured. Both profiles can incur charges, including for unrelated documents. Select **Handwritten bill** before uploading for advanced mode. Otherwise the scan uses basic mode. Use **Add expense** to skip scanning.
4. Document AI returns the document type and purchase details. When a recognized bill has a merchant and no consistent category in your history, [Sarvam Prism](https://docs.sarvam.ai/api/token-factory/models/sarvam-prism) receives only the extracted merchant and short purchase description for categorization. If the prediction is uncertain, choose the category yourself.
5. Verify the merchant, purchase date, category and INR total, especially handwritten digits. Correct any errors and confirm to create the expense. A consistent previous category for the same merchant takes precedence over the suggested category. Failed reads can be retried or entered manually.

The private `receipts` container in Aspire’s persistent Azurite volume stores originals at `{profileId}/{yyyy}/{MM}/{billId}/original.{ext}`. PostgreSQL stores processing state and extracted fields in `bills`. Exact duplicate uploads reuse the same bill within a profile. Discarding a draft removes its file and row asynchronously. Documents classified as unrelated are removed and leave a rejection record. Confirmed originals remain available. Keep the app local because anyone who can reach the API can access the active profile’s receipts.

### Scan sample documents

Run `make demo` and open **Sample receipts** in the header. Preview a café receipt, a utility bill and a simulated handwritten kirana slip dated across the current and previous two calendar months. **Shuffle** generates fresh dates, amounts and receipt numbers locally. The slip uses the [Caveat font](src/Rupiq.Api/Demo/Fonts/OFL.txt).

Select the images to process and choose **Scan selected**. This uses the configured live receipt workflow and may consume credits. Previews are free. PostgreSQL stores extracted drafts in `bills` with source `Demo`, and the private blob container holds the originals. Confirm each result to save the linked expense in the sample ledger. Reopen unfinished drafts from **Chat → Recent receipts**. The generator is unavailable in personal mode.

### Optional pre-scan

Set `EnableClefPreScan` to `true` inside the existing `Sarvam` section in `src/Rupiq.Api/appsettings.json` and restart the API. The default is `false`. Both profiles use this setting and the same API key.

When enabled, [Clef](https://docs.sarvam.ai/api/token-factory/models/clef) receives a JPEG preview of the first page through Sarvam Decisions. By default, bills at 70% probability or higher proceed to Document AI. Clearly unrelated images at 95% or higher are rejected and removed. Other results, including apparently unrelated PDFs, require confirmation before extraction. Screening errors pause processing for retry or manual entry. Screening adds a paid decision call, so savings depend on how often it avoids extraction.

Set `Sarvam.ConfidenceThresholds` in the API settings using the [example](src/Rupiq.Api/appsettings.example.json) and restart the API. Values are inclusive probabilities from 0 to 1. `ClefAccept` (0.70) controls automatic extraction for predicted bills. `ClefReject` (0.95) controls automatic rejection for predicted unrelated images. `PrismCategory` (0.70) controls category suggestions even when Clef is off. Missing values use defaults. Invalid values stop startup.

## Make shortcuts

| Command | Purpose |
| --- | --- |
| `make` | Show all available commands |
| `make run` | Start with personal data |
| `make demo` | Start with sample data |
| `make build` | Build the solution |
| `make test` | Run tests |
| `make format` | Add missing C# braces and format the solution with the .NET SDK |
| `make migration NAME=AddGoals` | Generate an EF migration |
| `make doctor` | Check prerequisites and suggest fixes |
| `make setup` | Interactively install missing prerequisites |

## Expense profiles

By default, `aspire run` starts with a personal ledger. The first upload or saved expense creates the personal profile. The five categories are always available.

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
- **Grains** processes each bill using Orleans. **AI** handles previews and Sarvam requests. **Infrastructure** provides EF Core and blob storage. The API worker resumes pending bills from PostgreSQL on startup.
- Run `dotnet build` and `dotnet test` from the repository root.

## Expense amounts

Enter rupees in the dashboard. The API uses integer paise in `amountMinor`, and PostgreSQL stores them in `expenses.amount_minor` as `bigint`. For example, ₹125.25 is `12525`. Requests using the old `amount` field must switch to `amountMinor`. The seeder migrates existing amounts automatically on startup.

## Database setup

PostgreSQL defaults to port 5432. If occupied, set `PostgreSQL` → `Port` to an available port such as 5433 in `src/Rupiq.AppHost/appsettings.json`.

Aspire runs **Rupiq.Seeder** once PostgreSQL is ready. It applies pending EF Core migrations and exits. The API waits for exit code 0. A finished seeder is expected in the dashboard.

The migrations enable pgvector, create `users`, `bills`, `categories` and `expenses`, and insert five shared expense categories. Use lowercase snake_case for PostgreSQL identifiers, including explicit SQL constraints. EF tracks applied migrations in `ef_migrations_history`. The database volume persists between runs.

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

## Local secret checks

Install Gitleaks (e.g. `brew install gitleaks` on macOS), then run
`git config --local core.hooksPath .githooks` in each clone.
The pre-push hook checks outgoing commits for local settings files and
scans them with Gitleaks. New branches may trigger a full history scan.
Pushes are blocked if the scan fails. Local hooks can be bypassed.
