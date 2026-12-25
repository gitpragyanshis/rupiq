# Rupiq

Rupiq is a mobile-friendly personal finance assistant for tracking spending in Indian rupees. Add an expense, review a scanned bill or ask questions about your spending. The dashboard shows monthly trends, category totals and recent transactions.

**Keep personal mode local.** There is no sign-in yet. Anyone who can reach the running instance can access the active ledger and receipts and use configured AI services. Only share a temporary demo with synthetic data.

[Run locally](#run-locally) · [Use your own Sarvam key](#3-use-your-own-sarvam-api-key) · [Try the demo](#try-the-demo) · [How it works](#how-it-works) · [Make commands](#make-shortcuts) · [Database setup](#database-setup)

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

### 3. Use your own Sarvam API key

Each local installation uses the key you configure on the API server. You can skip this step for manual expenses, charts and basic English spending questions. Receipt scanning, multilingual chat and voice use your Sarvam credits, including in demo mode.

1. Sign in to the [Sarvam dashboard](https://indus.sarvam.ai/), open **API Keys** and create a key. Copy it immediately. [Sarvam only displays the full key once](https://docs.sarvam.ai/api-reference/authentication).
2. From the repository root, copy the [API settings example](src/Rupiq.Api/appsettings.example.json). This command skips the copy if you already have a local file.

   ```sh
   if [ ! -e src/Rupiq.Api/appsettings.json ]; then
     cp src/Rupiq.Api/appsettings.example.json src/Rupiq.Api/appsettings.json
   fi
   ```

3. Open `src/Rupiq.Api/appsettings.json`. In the existing `Sarvam` section, replace the empty `ApiKey` value with your key. Keep the other settings unchanged. This excerpt shows where the key goes.

   ```json
   {
     "Sarvam": {
       "ApiKey": "PASTE_YOUR_KEY_HERE"
     }
   }
   ```

4. Save the file and start Rupiq below. If the app is already running, stop it with Ctrl+C and restart it.

> [!WARNING]
> Git ignores the local `appsettings.json`. Keep the tracked example key empty. Never paste a key into chat, a public demo, a screenshot or a commit. Anyone using a shared instance can consume the host’s credits. To use your own key, run your own local copy.

Aspire supplies the database, cache and storage connections. If port 5432 is occupied, create or edit `src/Rupiq.AppHost/appsettings.json` and merge in `{ "PostgreSQL": { "Port": 5433 } }` using a free port. This is a separate file from the API settings.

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

### 5. Verify your key

For a first run, use `make demo`. In the web app, open **Chat**, ask “Compare my grocery spending in October and November 2026”, then tap **Listen** on the reply. Check usage in your Sarvam dashboard. A simple monthly total can run locally even when the key is missing.

If **Listen** or **Voice** is missing, check that the key is in `src/Rupiq.Api/appsettings.json` under `Sarvam` and restart the stack. If AI requests fail, check your account’s API access and remaining credits. The [model and voice settings](#models-and-language-specific-voices) are optional.

## Try the demo

1. Start `make demo`. In **Overview**, select **December 2026** to see seeded transactions, even if the current month is empty.
2. Open **Ask Rupiq** and ask “How much did I spend on dining in November 2026?” Try a follow-up about December.
3. With an API key configured, open **Sample receipts**, preview a document and choose **Scan selected**. Review the extracted details and confirm the expense. Select the receipt’s month in **Overview** to see the updated total.
4. Without a key, use **Add expense** to test the same dashboard update manually.

The seeder imports the October–December 2026 transactions once. Later demo runs reuse the sample ledger, including your changes. Switching to `make run` leaves the sample ledger intact. The personal profile is created on first upload or save. Both profiles share the five built-in categories.

To start the test profile directly from a POSIX shell, use `SeedSampleData=true aspire run`.

### Sharing a temporary demo

Install Python 3, curl and [cloudflared](https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/) on your PATH. On macOS, `brew install cloudflared` installs the tunnel client.

1. In terminal 1, run `make demo`. Wait for **web** and **api** to become healthy in Aspire. Check that the dashboard shows **Shared demo** and review existing sample receipts and transactions.
2. In terminal 2, run `make share` from the repository root. Leave both terminals open.
3. Copy the generated `https://…trycloudflare.com` URL from terminal 2. Each launch creates a new temporary address.
4. Press Ctrl+C in terminal 2 to stop sharing. Stop the demo separately in terminal 1 before switching to personal mode.

`make share` discovers the current HTTPS web port through Aspire. It checks both projects’ demo flags and verifies the sample dashboard. It refuses personal mode, missing or ambiguous projects and unhealthy endpoints. The tunnel stops if the web health check fails. After an Aspire restart, run `make share` again.

Anyone with the URL shares the same writable demo ledger. Use synthetic data only. The web app also rejects Cloudflare requests in personal mode. This check does not provide authentication. Never forward the Aspire dashboard, API or database.

Demo mode applies a shared outbound AI budget in PostgreSQL. Configure `Sarvam.DemoLimits` in the [API settings](src/Rupiq.Api/appsettings.example.json) and restart to change it.

| Setting | Default | Scope |
| --- | ---: | --- |
| `RequestsPerMinute` | 12 | All visitors and background jobs per clock minute |
| `RequestsPerDay` | 80 | All AI submissions per UTC calendar day |
| `ScansPerDay` | 10 | Document extraction submissions within the daily total |

The API reserves a slot before each outbound submission, including failed attempts. Reading job status and results is exempt. One question can use several requests for language detection, translation, tools, coaching and voice. These limits cap requests, not monetary cost, file storage or individual visitor usage. Set either request limit to zero to pause new AI submissions in demo mode. Manual entry and basic English questions still work. Personal mode is unaffected.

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
    Web -->|Speak| STT["Saaras transcription via API"]
    STT --> Draft["Review and edit transcript"]
    Draft -->|Send| API
    API -->|Question| Language["Detect or select language and translate when needed"]
    Language --> Chat{"Handled locally?"}
    Chat -->|Yes| Calc["Local .NET calculations on saved expenses in this profile"]
    Chat -->|No, key configured| Agent["Microsoft Agent Framework and Sarvam 105B"]
    Agent -->|Read-only spending tool| Calc
    Agent -->|Coaching| Reply["Chat response"]
    Calc --> Reply
    Reply --> Localize["Translate prose and attach unchanged ledger facts"]
    Localize -->|Listen where supported| Audio["Bulbul v4 Flash audio via API"]
```

Only confirmed expenses affect spending totals. The API scopes queries to the active user ID and calculates amounts in integer paise. The model can request a spending calculation but cannot save an expense.

## Chat

Open **Ask Rupiq** to type a question or attach one optional JPG, PNG or PDF. Press Enter to send or Shift+Enter for a new line. A receipt requires review and confirmation before saving. Chat history lasts for the current interactive session and clears on reload.

### Ask in your language

**Chat → Speak** records a single message for review. **Chat → Voice** opens a separate hands-free conversation. Both require a configured API key.

Set `Sarvam.ApiKey` in the ignored API settings and restart. Open **Chat** and choose **Auto-detect** or a language. The browser remembers the selection, and you can change it between questions. If detection struggles with a short or mixed-language question, select the language explicitly.

Auto-detect uses [Saaras language detection](https://docs.sarvam.ai/api/api-guides-tutorials/speech-to-text/realtime-streaming) across 23 spoken input languages. If the transcript is tagged English or has no recognized language, Rupiq checks it with [Sarvam text detection](https://docs.sarvam.ai/api-reference/text/identify-language) to catch Indian languages written in Latin letters. This second check supports the 11 playback languages and counts as one AI request. Manual selections bypass detection. For the other 12 languages, choose the language explicitly for typed messages.

1. Type a question such as “मैंने इस महीने कितना खर्च किया?” or tap **Speak**. Microphone access requires HTTPS or localhost and browser permission. On a phone connecting to another computer, use a trusted HTTPS address.
2. Tap **Stop** to transcribe, or **Cancel** to discard. Recording stops automatically after 28 seconds. Review and edit the transcript before tapping **Send**.
3. Tap **Listen** on a supported reply. Use the audio controls to pause or replay. Replies over 2,500 characters stay in text. Without an API key, basic English spending questions still work.

| Capability | Languages |
| --- | --- |
| Text, voice input and spoken replies | Bengali, English, Gujarati, Hindi, Kannada, Malayalam, Marathi, Odia, Punjabi, Tamil, Telugu |
| Text and voice input with written replies | Assamese, Bodo, Dogri, Kashmiri, Konkani, Maithili, Manipuri, Nepali, Sanskrit, Santali, Sindhi, Urdu |

[Saaras v4](https://docs.sarvam.ai/api/api-guides-tutorials/models/saaras) transcribes audio. [Text language detection](https://docs.sarvam.ai/api-reference/text/identify-language) and [Sarvam Translate v1](https://docs.sarvam.ai/api-reference/text/translate-text) bridge non-English questions to the English tools. [Sarvam 105B](https://docs.sarvam.ai/api/token-factory/models/sarvam-105b) handles routing and coaching. For the 11 playback languages, common spending questions use local sentence templates and coaching uses the original question with everyday-language instructions. Totals, purchase amounts and comparisons are calculated in .NET. Dates and counts in the calendar footer stay on screen during playback. Other reports and text-only languages use translated headings with locally formatted figures. [Bulbul v4 Flash](https://docs.sarvam.ai/api/api-guides-tutorials/models/bulbul) provides playback in 11 languages.

Voice and translation requests can incur charges. Audio goes to the provider for transcription and the requested reply, including any financial details, goes for speech synthesis. Rupiq does not save audio to PostgreSQL or blob storage. Use synthetic data for the demo.

### Hands-free conversations

Start the stack through Aspire so the web server receives the internal API address. Open **Chat → Voice**, choose a spoken language or automatic detection, and tap **Start conversation**. Allow microphone access over HTTPS or localhost. Try “What was my biggest purchase?” and then “What about last month?”

- Pause briefly to send your question. The app reads the reply aloud and listens again automatically. Speak over the reply or tap **Interrupt** to stop it. Headphones help prevent speaker echo.
- **Mute** disables the microphone track and cancels the current turn. **End call** releases the microphone. Leaving the page or hiding the tab closes the call. A call also pauses after 45 seconds idle or five minutes total. Each spoken question is limited to 28 seconds.
- Expand **Transcript** to read the conversation. Voice uses its own recent history of up to six completed exchanges for follow-ups. It queries saved expenses for the active ledger. Unsent drafts, attachments and chat history stay in the original chat.
- The selector lists the 11 playback languages above. If automatic detection returns another supported language, the response appears in writing. Voice uses the same shared demo budget, including one transcription reservation per utterance. Switch to chat if the network is unreliable or the browser cannot use AudioWorklet.

The browser detects speech locally and streams mono 16 kHz PCM through a same-origin WebSocket. The API connects to [Saaras realtime](https://docs.sarvam.ai/api/api-guides-tutorials/speech-to-text/realtime-streaming) and displays partial transcripts. Only a final question reaches the spending tools. The spoken answer is then synthesized using [Bulbul v4 Flash HTTP streaming](https://docs.sarvam.ai/api-reference/text-to-speech/convert-stream). The API key stays on the server.

### Spending questions

Common questions work without a key. Try “What was my biggest purchase?” followed by “What about last month?” or “How much did I spend on dining in November?” The API uses the server calendar and includes both ends of a date range. Only saved expenses count. A selected receipt is shown separately until confirmed.

For other questions, set `Sarvam.ApiKey` in the API settings. Microsoft Agent Framework uses [Sarvam 105B tool calling](https://docs.sarvam.ai/api/token-factory/chat-completions) to select a single read-only operation. Try “Compare my grocery spending in October and November”, “Show my five biggest purchases this year” or “Which merchants do I visit most often?” Recurring merchants means purchases in at least two distinct months, which can include ordinary repeat purchases.

The API binds queries to the active personal or demo user ID. It checks receipt ownership independently. The browser and model cannot choose the user ID. Local .NET code filters and ranks expenses, sums integer paise, compares periods and formats INR. A financial tool returns its answer directly. The model receives the question, up to six previous exchanges (which can contain amounts), the date and whether a receipt is selected. Qualitative coaching uses a separate streaming Sarvam 105B Conversations call with the question and up to three top category names. A chat question sent during scanning waits in the current session until receipt details are available.

## Models and language-specific voices

Edit the existing `Sarvam` section of `src/Rupiq.Api/appsettings.json`. The [example settings](src/Rupiq.Api/appsettings.example.json) list every default, including all 11 voices. Keep your API key in the ignored local file. Restart the API after changes.

**Chat → Listen** and **Chat → Voice** both use `Models.TextToSpeech` and select a speaker from `Voices` using the reply language. Chat returns MP3 audio. Hands-free conversations stream 16 kHz mono PCM. Changing a voice changes both experiences.

For example, to change just the Odia speaker, merge this entry into the existing settings. Other languages retain their defaults.

```json
{
  "Sarvam": {
    "Voices": {
      "od-IN": "niranjan_or_companion"
    }
  }
}
```

Choose exact, lowercase persona IDs from the [Bulbul voice catalogue](https://docs.sarvam.ai/api/api-guides-tutorials/text-to-speech/voices). Odia uses `od-IN` as the settings key and `or` inside the persona ID. The default is `rashmita_or_companion`. The app handles the separate realtime transcription code automatically.

| Key under `Sarvam.Models` | Default | Other allowed IDs |
| --- | --- | --- |
| `SpeechToText` | `saaras:v4` | `saaras:v3` |
| `RealtimeSpeechToText` | `saaras:v4` | `saaras:v3-realtime` |
| `TextToSpeech` | `bulbul:v4-flash` | `bulbul:v3` |
| `ToolCalling` | `sarvam-105b` | `sarvam-105b-conversations` |
| `Conversation` | `sarvam-105b-conversations` | `sarvam-105b` |
| `Translation` | `sarvam-translate:v1` | — |
| `Categorization` | `sarvam-prism` | — |

The API checks the model allowlist, playback languages and speaker ID format at startup. The provider checks whether the exact speaker exists. For an explicit v3 rollback, remove the v4 `Voices` entries to use `shubh`, or supply classic v3 speaker names. There is no automatic model fallback. Document AI uses its extraction endpoint. Optional Clef screening remains controlled separately by `EnableClefPreScan`.

## AI provider policy

By default Rupiq uses only Sarvam's own models through official Sarvam APIs and the hackathon products listed in [AGENTS.md](AGENTS.md). This applies to all current and future AI features. External inference gateways are excluded. The sole third-party exception is optional Clef receipt screening through Sarvam. If Sarvam is unavailable, receipts support manual entry.

## Receipt processing

1. [Configure the API key](#3-use-your-own-sarvam-api-key) for automatic extraction, or choose manual entry after uploading.
2. Open **Chat** or **Ask Rupiq**. Attachments are optional. Drop or select a JPEG, PNG or unlocked PDF (10 MB maximum, up to five pages). On mobile, you can also take a photo. For handwritten slips, include all four corners, select handwriting and optionally choose the language. Review the attachment and press **Send**.
3. After local file validation and duplicate checks, by default each new upload automatically goes to [Sarvam Document AI](https://docs.sarvam.ai/doc-ai/extract/configuration) when a key is configured. Both profiles can incur charges, including for unrelated documents. Select **Handwritten bill** before uploading for advanced mode. Otherwise the scan uses basic mode. Use **Add expense** to skip scanning.
4. Document AI returns the document type and purchase details. When a recognized bill has a merchant and no consistent category in your history, [Sarvam Prism](https://docs.sarvam.ai/api/token-factory/models/sarvam-prism) receives only the extracted merchant and short purchase description for categorization. If the prediction is uncertain, choose the category yourself.
5. Verify the merchant, purchase date, category and INR total, especially handwritten digits. Correct any errors and confirm to create the expense. A consistent previous category for the same merchant takes precedence over the suggested category. Failed reads can be retried or entered manually.

The private `receipts` container in Aspire’s persistent Azurite volume stores originals at `{profileId}/{yyyy}/{MM}/{billId}/original.{ext}`. PostgreSQL stores processing state and extracted fields in `bills`. Exact duplicate uploads reuse the same bill within a profile. Discarding a draft removes its file and row asynchronously. Documents classified as unrelated are removed and leave a rejection record. Confirmed originals remain available. Keep personal data local because anyone who can reach the API can access the active profile’s receipts.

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
| `make share` | Share an already running demo via Cloudflare Tunnel |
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
