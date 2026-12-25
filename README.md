# Rupiq

Rupiq is a mobile-friendly personal finance assistant for tracking spending in Indian rupees. Add an expense, review a scanned bill or ask questions about your spending. The dashboard shows monthly trends, category totals and recent transactions.

**Keep Rupiq local.** There is no sign-in yet. Anyone who can reach the running instance can access the active ledger and receipts and use configured AI services.

[Run locally](#run-locally) · [Try the demo](#try-the-demo) · [How it works](#how-it-works) · [Make commands](#make-shortcuts) · [Database setup](#database-setup)

## Run locally

### 1. Get the project

Install Git and GNU Make and use a POSIX shell (Git Bash on Windows). Run all subsequent commands from the repository root.

```sh
git clone https://github.com/gitpragyanshis/rupiq.git
cd rupiq
```

### 2. Check prerequisites

```sh
make doctor
make setup  # Only if prerequisites are missing
make doctor
```

1. `make doctor` checks the .NET 10 SDK, trusted development HTTPS certificate, Aspire CLI 17 and a reachable Docker or Podman runtime. It prints suggested fixes without installing anything.
2. Skip `make setup` if everything passes. Otherwise, it prompts before each installation or certificate trust change. Press Enter to skip a command. Package managers may request administrator access. Start your container runtime yourself, reopen the terminal if PATH changed, and rerun `make doctor`.

Setup suggests Homebrew on macOS, apt or dnf on Linux, and WinGet on Windows. Package availability depends on your configured repositories. For manual setup, see the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), [Aspire CLI](https://aspire.dev/get-started/install-cli/) and [Docker](https://docs.docker.com/get-started/get-docker/) guides. If you already have another Aspire version, review the suggested command before changing it.

### 3. Configure local settings (optional)

You can start with **no API key**. Manual expense entry, charts and basic spending questions work locally. Aspire supplies the service connections. You do not need a separate PostgreSQL installation.

- **AI features** — To scan receipts or use AI chat, copy the [API settings example](src/Rupiq.Api/appsettings.example.json) using the command below. Set `Sarvam.ApiKey` in the resulting file. If it already exists, edit it in place.
- **Port conflict** — If another service uses port 5432, create or edit `src/Rupiq.AppHost/appsettings.json` and merge in `{ "PostgreSQL": { "Port": 5433 } }`. Choose any free port.

```sh
cp -n src/Rupiq.Api/appsettings.example.json src/Rupiq.Api/appsettings.json
```

Both local settings files are ignored by Git. Keep secrets out of the example file. Restart the stack after changing settings.

### 4. Start Rupiq

| Command | What opens |
| --- | --- |
| `make run` | Your personal ledger, empty on first use |
| `make demo` | A separate test ledger with 84 sample expenses |

> [!IMPORTANT]
> **Demo mode is temporary and for testing only. It will be removed.** Use synthetic documents in this mode. Scanning receipts and using AI chat can consume real API credits in either mode.

Run **one** of the commands above. Both run `make doctor` first. On first launch, allow time for package and container image downloads.

1. Open the Aspire dashboard URL printed in the terminal.
2. Wait for **seeder** to finish successfully and **api** and **web** to become healthy. The seeder applies migrations automatically.
3. Open the **web** endpoint from the dashboard. The web port can change between runs.
4. Press Ctrl+C in the terminal to stop Rupiq before switching modes. The database and receipt files persist across restarts.

Without Make, run `aspire run` after installing the prerequisites. This skips the Makefile checks.

## Try the demo

1. Start `make demo`. In **Overview**, select **December 2026** to see seeded transactions, even if the current month is empty.
2. Open **Ask Rupiq** and ask “How much did I spend on dining in November 2026?” Try a follow-up about December.
3. With an API key configured, open **Sample receipts**, preview a document and choose **Scan selected**. Review the extracted details and confirm the expense. Select the receipt’s month in **Overview** to see the updated total.
4. Without a key, use **Add expense** to test the same dashboard update manually.

The seeder imports the October–December 2026 transactions once. Later demo runs reuse the sample ledger, including your changes. Switching to `make run` leaves the sample ledger intact. The personal profile is created on first upload or save. Both profiles share the five built-in categories.

To start the test profile directly from a POSIX shell, use `SeedSampleData=true aspire run`.

## How it works

```mermaid
flowchart TD
    Web["Blazor web app"] --> API["ASP.NET Core API selects the active profile"]
    API -->|Manual expense| Save["Save expense in PostgreSQL"]
    API -->|Receipt| Check["Validate file and check for duplicates"]
    Check -->|Existing file| Existing["Reopen existing bill"]
    Check -->|New file| Blob["Store original in private Azurite storage"]
    Blob --> Grain["Orleans processes the bill"]
    Grain -->|Scanning enabled| Scan["Document AI extracts bill details"]
    Scan -->|Recognized bill| Category["Use merchant history or ask Prism"]
    Category --> Review["Review and correct the draft"]
    Grain -->|Manual entry| Review
    Review -->|User confirms| Save
    Save --> Dashboard["Refresh dashboard totals"]
    API -->|Question| Chat{"Handled locally?"}
    Chat -->|Yes| Calc["Local .NET calculations on saved expenses in this profile"]
    Chat -->|No, key configured| Agent["Microsoft Agent Framework and Sarvam 105B"]
    Agent -->|Read-only spending tool| Calc
    Agent -->|Coaching| Reply["Chat response"]
    Calc --> Reply
```

Only confirmed expenses affect spending totals. The API scopes queries to the active user ID and calculates amounts in integer paise. The model can request a spending calculation but cannot save an expense.

## Chat

Open **Ask Rupiq** to type a question or attach one optional JPG, PNG or PDF. Press Enter to send or Shift+Enter for a new line. A receipt requires review and confirmation before saving. Chat history lasts for the current interactive session and clears on reload.

### Spending questions

Common questions work without a key. Try “What was my biggest purchase?” followed by “What about last month?” or “How much did I spend on dining in November?” The API uses the server calendar and includes both ends of a date range. Only saved expenses count. A selected receipt is shown separately until confirmed.

For other questions, set `Sarvam.ApiKey` in the API settings. Microsoft Agent Framework uses [Sarvam 105B tool calling](https://docs.sarvam.ai/api/token-factory/chat-completions) to select a single read-only operation. Try “Compare my grocery spending in October and November”, “Show my five biggest purchases this year” or “Which merchants do I visit most often?” Recurring merchants means purchases in at least two distinct months, which can include ordinary repeat purchases.

The API binds queries to the active personal or demo user ID. It checks receipt ownership independently. The browser and model cannot choose the user ID. Local .NET code filters and ranks expenses, sums integer paise, compares periods and formats INR. A financial tool returns its answer directly. The model receives the question, up to six previous exchanges (which can contain amounts), the date and whether a receipt is selected. Qualitative coaching uses a separate streaming Sarvam 105B Conversations call with the question and up to three top category names. A chat question sent during scanning waits in the current session until receipt details are available.

## AI provider policy

By default Rupiq uses only Sarvam's own models through official Sarvam APIs and the hackathon products listed in [AGENTS.md](AGENTS.md). This applies to all current and future AI features. External inference gateways are excluded. The sole third-party exception is optional Clef receipt screening through Sarvam. If Sarvam is unavailable, receipts support manual entry.

## Receipt processing

1. [Configure the API key](#3-configure-local-settings-optional) for automatic extraction, or choose manual entry after uploading.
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
