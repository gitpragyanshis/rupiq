# Rupiq

**Ask where your money went. Decide what to buy next. In your language.**

A café receipt, a UPI confirmation and a bank statement can all describe the same ₹289.25 payment. Rupiq connects those records, counts the purchase once and lets you ask about it by voice. Before your next purchase, it can check saved coupons and compare local offers against your spending.

[Try the demo](#try-the-demo) · [Sarvam AI](#where-sarvam-ai-fits) · [Architecture](#architecture) · [Run locally](#run-locally) · [Documentation](docs/README.md)

![Rupiq Overview showing ₹41,935 in sample spending, the previous month’s trend and a category breakdown](docs/screenshots/dashboard.png)

*Sample workspace on the running app. The screenshots below use synthetic transactions and emails.*

## Try the demo

Open the temporary link supplied by the presenter, or [run locally](#run-locally). Look for **Sample data only** before exploring. Each guest starts with an empty workspace that expires after 24 hours. No mailbox login is required.

| Step | Try this | What to look for |
| --- | --- | --- |
| 1 · Explore | On **Overview**, choose **Try live demo** for three months of synthetic spending. | Compare two months and see which category drives the savings tip. |
| 2 · Ask | In a new **Chat**, choose English, Hindi, Odia or Hinglish and select **Ask monthly total**. | Check the answer against Overview. Select **Voice** to continue hands-free. |
| 3 · Find offers | On **Overview**, simulate three coupon emails. Once processed, open **Savings → Coupons**. | Each card explains how your purchase history affects its ranking. Open the original email to check the terms. |
| 4 · Compare | In **Chat**, try `/smartbuy Apple AirPods 4`. Choose a variant if asked, then **Add to wishlist** and enter a target price. | In **Savings → Wishlist**, refresh prices manually or try **Simulate matching coupon**. |

For the reconciliation demo, [follow a café payment through the inbox](docs/demo.md#reviewer-walkthrough). The simulator supplies the emails and attachments. Sarvam processes them using the configured API key. Simulations stay separate from the personal ledger.

### Check spending, plan a purchase and log expenses

- Open **Money Doctor** on Overview after loading sample history. It compares the same number of days in both months, flags possible recurring costs and shows the transactions behind each category. Pick a category and adjust the percentage to model a possible cut. The estimate rounds down to whole paise. Totals include every recorded day, even when the previous month was shorter.
- Open **Can I afford it?** and enter Phone, ₹42,000 available, ₹12,000 in bills, ₹8,500 for other essentials, ₹5,000 protected savings and ₹25,000 price. The shortfall is ₹8,500. Choose **Compare within budget** to review a Smart Buy draft capped at ₹16,500, or **Plan savings** to draft a goal. The form resets when you leave Overview.
- With Sarvam configured, choose **Chat → Log expenses by voice or text**. Select Odia, tap the composer microphone and say “ଚା ପାଇଁ ୫୦ ଟଙ୍କା ଆଉ ପେଟ୍ରୋଲ ପାଇଁ ୫୦୦ ଟଙ୍କା ଖର୍ଚ୍ଚ କଲି।” Check the digits in the transcript and send it. Review the suggested categories, then send “ପେଟ୍ରୋଲ ୪୫୦” to correct the amount. Check the revised ₹500 total and select **Read back**. **Confirm and save** writes the whole list. A potential duplicate blocks the entire batch. Cancel discards the draft. The separate hands-free call remains read-only.

Voice drafts are for today only. Saaras transcribes audio and Sarvam 105B proposes labels and categories. Rupiq verifies the amounts against the transcript in order, assigns the date locally and applies corrections only when one exact item and one amount match. Enter digits manually if speech recognition spells out numbers. Use **Add expense** for other dates.

### Ask by text or voice

<table>
<tr>
<td width="72%"><img src="docs/screenshots/answer.png" alt="Hindi chat reporting the same ₹41,935 monthly total as Overview and an estimated saving from reducing dining by 10%"></td>
<td width="28%"><img src="docs/screenshots/call.png" alt="Rupiq Voice with automatic language detection and the Start conversation button"></td>
</tr>
</table>

The Hindi question asks for this month’s total. The answer matches the dashboard and suggests a concrete change. Reducing ₹8,387 of dining expenses by 10% would save **₹838.70**.

### See why a coupon matters

![Three simulated offers in Savings with minimum spends, caps, expiry dates, average purchases and estimated savings](docs/screenshots/coupons.png)

In this sample, a 15% Swiggy coupon has a ₹299 minimum and a ₹150 cap. Ask **“Coupons for Swiggy ₹800”** and the eligible discount is ₹120. The estimated saving on the card uses past orders, so it can differ from the calculation for this order.

## What we tested

The latest local run passed all 330 tests, including seven PostgreSQL integration cases. To include those cases, set `RUPIQ_TEST_POSTGRES` to the connection string for an isolated, migrated test database with pgvector before running `dotnet test tests/Rupiq.Tests`. The tests simulate AI responses. Live extraction accuracy can vary.

| Selected test suites | Passing cases | What to check |
| --- | ---: | --- |
| ReconciliationChainTests and InboxEvidenceTests | 4 | Reference conflicts, ambiguous purchases and grouping by confirmed expense ID |
| HistoryTests | 3 | Generated spending and current-month proration |
| MultilingualInboxTests | 31 | Multilingual inbox examples |
| ChatLanguageTests | 34 | Language handling in conversation |

For a live check, [trace a sample payment](docs/demo.md#reviewer-walkthrough) and compare the current month’s dashboard total against fresh chats in different languages before changing the ledger.

## Where Sarvam AI fits

Rupiq supports **23 chat languages** and **11 spoken reply languages**. Text and voice share the same conversation and read-only tools. Expense entry uses a separate review and confirmation step.

| Sarvam capability | What it does in Rupiq |
| --- | --- |
| **Sarvam 105B** | Interprets follow-ups, asks for missing details, selects tools and maps shopping requests to relevant coupon merchants. |
| **Prism** | Classifies inbox messages and extracts payment or coupon details from text. [See an extracted receipt](docs/demo.md#inside-the-sample-inbox). |
| **Document AI** | Reads uploaded bills and attached documents for review and reconciliation. |
| **Saaras** | Transcribes spoken questions and supports language detection. |
| **Sarvam Translate** | Localizes replies while Rupiq checks the figures against the original. |
| **Bulbul** | Reads the concise answer aloud. Detailed evidence stays in the transcript. |
| **Cowork** | Runs a private web-search agent for current Bengaluru listings, delivery, installation and offers. [Configure the agent](docs/smart-buy.md). |

## Architecture

Aspire starts the Blazor web app, ASP.NET Core API, PostgreSQL and Azurite. The API hosts the Orleans grains and [background workers](docs/architecture.md#background-processing). Chat and voice share a separate request path.

### From a question to a verified answer

> Compare AirPods 4 offers, check my coupons, show my wishlist and tell me how this purchase would affect my spending this month.

The [Microsoft Agent Framework workflow](src/Rupiq.Api/Workflows/ConversationWorkflow.cs) validates the plan and runs independent reads in parallel. For a slower web search, chat can show local results first. Voice displays the preview as a caption and speaks the final summary.

```mermaid
flowchart TD
    Text[Chat] --> Plan[Sarvam 105B planner]
    Voice[Voice via Saaras] --> Plan
    Plan -->|Missing detail| Ask[Ask a follow-up]
    Plan -->|Validated reads| Fork{Run requested branches}
    Fork --> Products[Search products via Cowork]
    Fork --> Coupons[Read saved coupons]
    Fork --> Wishes[Read wishlist]
    Fork --> History[Read spending history]
    Products & Coupons & Wishes & History --> Join[Combine evidence]
    Join --> Calculate[Compare offers and compute spending impact]
    Calculate --> Answer[Chat reply and optional Bulbul audio]
```

**What counts as a price?** Rupiq checks the product, merchant, source evidence and Bengaluru availability. It adds verified delivery and installation costs and subtracts at most one qualifying public coupon. Unknown fees remain visible. Bank, EMI, exchange and membership deals stay separate. An incomplete cost cannot enter the spending projection.

Verified listings are cached for ten minutes per workspace, agent, city, product and date. Manual wishlist refresh bypasses the cache. [Explore the five tools and Aspire traces](docs/chat.md#conversation-agents-and-read-only-tools).

### From multiple records to one expense

```mermaid
flowchart LR
    Inbox[Sample inbox] --> Queue[PostgreSQL work queue]
    Bill[Receipt upload] --> Queue
    Queue --> Workers[Background workers and Orleans]
    Workers --> AI[Prism and Document AI]
    AI --> Check{Validate and match}
    Check -->|Confirmed duplicate| Link[Link existing expense]
    Check -->|Uncertain| Review[Ask for review]
    Check -->|Confirmed purchase| Ledger[Record expense once]
    Check -->|Coupon| Savings[Save offer]
```

Amounts are calculated in integer paise. The application checks references, merchants, dates and amounts before linking records. A possible duplicate waits for a decision. [Review the matching rules](docs/demo.md#how-rupiq-avoids-counting-a-purchase-twice) · [Explore the architecture](docs/architecture.md)

## What we tested

| Check | Observed result |
| --- | --- |
| Offline regression suite | 295 tests passed |
| Live Sarvam 105B routing | One combined wishlist, coupon and spending request per locale selected all three reads in 23 of 23 locales |
| Voice workflow | Synthetic audio exercised the same three reads in all 11 playback languages, verified in Aspire |
| One live shopping request | Local preview after 1.85 seconds and final response after 17.28 seconds |

These are sample runs. Wording and provider latency matter. During screenshot capture, a combined Hindi spending and savings question produced an invalid plan. Asking for the monthly total separately worked. In the shopping run, none of 30 search results confirmed local availability, so Rupiq withheld the price.

## Run locally

Install the .NET 10 SDK, Aspire CLI 17, GNU Make and Docker or Podman. From the repository root, run the following commands.

```sh
make doctor
make run
```

Open **web** in the Aspire dashboard after **seeder** finishes and the API and web app are healthy. Choose **Generate history** to enter the sample workspace.

Manual expenses and charts work without a key. For AI features, [configure your Sarvam key](docs/local-development.md#3-use-your-own-sarvam-api-key) and restart. Live shopping also requires [manual Cowork setup](docs/smart-buy.md).

> [!WARNING]
> Personal mode has no sign-in. Keep it local. Only [share a temporary guest demo](docs/demo.md#sharing-a-temporary-demo) with synthetic data. AI requests consume the host’s Sarvam credits.

[Full documentation](docs/README.md) · [Make commands](docs/local-development.md#make-shortcuts) · [Storage and migrations](docs/database.md) · [AI provider policy](docs/sarvam.md#ai-provider-policy)
