# Rupiq

A mobile-first savings coach built with Blazor and Fluent UI. This scaffold starts a landing page, a health endpoint and a local Orleans silo. Bill processing, voice, retrieval and Sarvam calls are still to be implemented.

## Run locally

Install the .NET 10 SDK and Aspire CLI 17. Start a Docker-compatible container runtime. For local HTTPS, run `dotnet dev-certs https --trust` once.

From the repository root, run `aspire run`. Open the **web** endpoint in the Aspire dashboard. The first run downloads container images. Stop the stack with Ctrl+C.

No API key is needed for the scaffold. For future Sarvam integration, copy `src/Rupiq.Api/appsettings.example.json` to `src/Rupiq.Api/appsettings.json` if it doesn't already exist. Keep the example free of secrets.

## Solution

- **AppHost** starts PostgreSQL with pgvector, Redis, Azurite, the API and the web app. Aspire supplies the connection strings named `rupiq`, `cache` and `bills`.
- **Web** hosts Interactive Server Blazor. **Api** hosts the local Orleans silo. Both use **ServiceDefaults** for discovery, telemetry and `/health`.
- **Core** defines bill stages. **Contracts** holds the shared API models.
- **Grains** defines the bill grain interface. **AI** holds the extraction contract and Microsoft Agent Framework packages. **Infrastructure** contains the EF Core context. There are no migrations or durable grain stores yet.
- Run `dotnet build` and `dotnet test` from the repository root.

## Local secret checks

Install Gitleaks (e.g. `brew install gitleaks` on macOS), then run
`git config --local core.hooksPath .githooks` in each clone.
The pre-push hook checks outgoing commits for local settings files and
scans them with Gitleaks. New branches may trigger a full history scan.
Pushes are blocked if the scan fails. Local hooks can be bypassed.
