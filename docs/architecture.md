# System architecture

[← Rupiq](../README.md) · [Documentation](README.md)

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

## Background processing

PostgreSQL holds pending work in the bill and inbox records. The API polls those rows, so a restart can resume unfinished work without Redis. Original receipt files live in private blob storage.

| Worker | Work it selects | Processing |
| --- | --- | --- |
| [InboxWorker](../src/Rupiq.Api/Workers/InboxWorker.cs) | Queued, approved or in-progress messages from unexpired sample workspaces every two seconds | Dispatches each message ID to an Orleans email grain |
| [BillWorker](../src/Rupiq.Api/Workers/BillWorker.cs) | Pending uploads, extraction and discard work for personal or active guest ledgers every three seconds | Dispatches each bill ID to an Orleans bill grain |

Each worker takes up to eight IDs per poll and handles up to two concurrently. [Follow inbox classification and matching](inbox.md#inbox-processing-and-matching) or [inspect the conversation graph in Aspire](chat.md#execution-order-and-aspire-traces).

## Solution

- **AppHost** starts PostgreSQL with pgvector, Azurite, the API and the web app. Aspire supplies the connection strings named `rupiq` and `bills`.
- **Web** hosts Interactive Server Blazor. **Api** hosts the local Orleans silo. Both use **ServiceDefaults** for discovery, telemetry and `/health`.
- **Core** contains the business entities in `Entities/` and enums in `Enums/`. EF Core maps those same classes through `Rupiq.Infrastructure/Data/Configurations/`. **Contracts** defines the request and response types shared by the API and web app.
- **Grains** processes bills and inbox messages using Orleans. **AI** handles previews and Sarvam requests. **Infrastructure** provides EF Core and blob storage. The API worker resumes pending bills from PostgreSQL on startup.
- Run `dotnet build` and `dotnet test` from the repository root.
