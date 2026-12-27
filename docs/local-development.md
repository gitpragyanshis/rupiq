# Local development

[← Rupiq](../README.md) · [Documentation](README.md)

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

Each local installation uses the key you configure on the API server. You can skip this step for manual expenses, charts and basic English spending questions. Inbox and coupon extraction, receipt scanning, multilingual chat and voice use your Sarvam credits, including in demo mode.

1. Sign in to the [Sarvam dashboard](https://indus.sarvam.ai/), open **API Keys** and create a key. Copy it immediately. [Sarvam only displays the full key once](https://docs.sarvam.ai/api-reference/authentication).
2. From the repository root, copy the [API settings example](../src/Rupiq.Api/appsettings.example.json). This command skips the copy if you already have a local file.

   ```sh
   if [ ! -e src/Rupiq.Api/appsettings.json ]; then
     cp src/Rupiq.Api/appsettings.example.json src/Rupiq.Api/appsettings.json
   fi
   ```

3. Open `src/Rupiq.Api/appsettings.json`. In the existing `Sarvam` section, replace the empty `ApiKey` value with your key. For live shopping searches, also follow [Set up Smart Buy in Cowork](smart-buy.md#set-up-smart-buy-in-cowork). This excerpt shows where the key goes.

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

Run `make run`. This checks prerequisites with `make doctor` and starts Aspire. Allow time for package and container image downloads on first launch.

The hackathon build defaults to guest-only mode, including on localhost. Each browser gets a sample workspace that expires after 24 hours. The API disables personal ledger access and the sample workspace has no personal workspace switch. Existing personal data stays intact. Use synthetic documents only. AI features can consume credits.

For private development, set `GuestOnly=false` in both the web and API service configurations and restart both services. Shared web requests still use sample workspaces.

1. Open the Aspire dashboard URL printed in the terminal.
2. Wait for **seeder** to finish successfully and **api** and **web** to become healthy. The seeder applies migrations automatically.
3. Open the **web** endpoint from the dashboard. The web port can change between runs.
4. Press Ctrl+C in the terminal to stop Rupiq. The database and receipt files persist across restarts.

Without Make, run `aspire run` after installing the prerequisites. This skips the Makefile checks.

### 5. Verify your key

For a first run, use `make run`. Generate history on **Overview**, open **Chat**, ask “How much did I spend on groceries last month?”, then tap **Listen** on the reply. Check usage in your Sarvam dashboard. A simple monthly total can run locally even when the key is missing.

If **Listen** or **Voice** is missing, check that the key is in `src/Rupiq.Api/appsettings.json` under `Sarvam` and restart the stack. If AI requests fail, check your account’s API access and remaining credits. The [model and voice settings](sarvam.md#models-and-language-specific-voices) are optional.

## Make shortcuts

| Command | Purpose |
| --- | --- |
| `make` | Show all available commands |
| `make run` | Start the guest-only sample dashboard |
| `make share` | Share an already running demo via Cloudflare Tunnel |
| `make build` | Build the solution |
| `make test` | Run tests |
| `make format` | Add missing C# braces and format the solution with the .NET SDK |
| `make migration NAME=AddGoals` | Generate an EF migration |
| `make doctor` | Check prerequisites and suggest fixes |
| `make setup` | Interactively install missing prerequisites |

### Offline inbox check

Start the demo with an empty API key and the default two batches per workspace. Run `Sarvam__ApiKey='' make run` in a POSIX shell to override a local key for this run. Copy the local **api** address from Aspire and pass it to `python3 scripts/check_inbox.py http://localhost:<api-port>`, substituting the actual address and scheme. The script refuses live AI processing, creates two temporary guests, checks that unscanned emails and coupons cannot create entries, verifies manual matching, statement preview, access boundaries and concurrency, then resets both. It simulates confirmed receipt fields via manual review. The .NET tests use simulated provider responses.

## Local secret checks

Install Gitleaks (e.g. `brew install gitleaks` on macOS), then run
`git config --local core.hooksPath .githooks` in each clone.
The pre-push hook checks outgoing commits for local settings files and
scans them with Gitleaks. New branches may trigger a full history scan.
Pushes are blocked if the scan fails. Local hooks can be bypassed.
