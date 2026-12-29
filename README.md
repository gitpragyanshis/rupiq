# Rupiq

**One payment. Three records. One expense.**

Rupiq is a multilingual personal finance assistant for people who pay by UPI, keep paper receipts and get bills in more than one language. It connects the records behind a purchase, explains what changed this month and helps you decide what you can afford next.

**[Try Live Demo](https://negotiation-jerusalem-separately-assumed.trycloudflare.com/?sample=1)** · [Demo Walkthrough](#demo-walkthrough) · [Live results](#what-we-verified) · [How it works](#how-it-works) · [Run locally](#run-locally) · [Beyond the hackathon](#beyond-the-hackathon)

In a live demo, a café receipt, a UPI confirmation and a bank statement each showed **₹320.25**. Adding all three would put **₹960.75** on the dashboard. Rupiq recorded ₹320.25 once and linked the other two records. You can open each source and see why ₹640.50 was excluded.

![Inbox showing the three Mango Leaf Cafe records, one recorded expense and two linked sources](docs/screenshots/reconciliation.png)

*Personal Finance · 23 chat languages · 11 spoken reply languages · Built with Sarvam AI*

## From a receipt to a buying decision

```mermaid
flowchart TD
    A["Overview · Generate sample history, emails and coupons"] --> B["Inbox · Review receipts and see duplicates linked"]
    B --> C["Ask by voice or text in your language<br/>Where did my money go?"]
    C --> D["Money Doctor · Explore what you could save"]
    D --> E{"Can I afford it after bills,<br/>essentials and savings?"}
    E -->|Save for later| F["Plan savings in Chat"]
    E -->|Compare within budget| G["Smart Buy · Check price and delivery<br/>on merchant pages using your PIN"]
    G --> H["Savings · Track a target price<br/>and check matching coupons"]
```

## Demo Walkthrough

Select **Try Live Demo** above. If the temporary tunnel is offline, [run locally](#run-locally). Look for **Sample data only**. A guest workspace lasts 24 hours. The emails, documents, coupon codes and spending history are synthetic. The configured Sarvam APIs process them live. No bank or mailbox sign-in is needed.

**Start on Overview → Generate sample data.** Each generator opens a form before it creates anything.

| Try this | See the result |
| --- | --- |
| **Spending history** → choose 3 or 6 months | Open **Money Doctor**. Compare the same days across months, inspect the largest increase and try a 10% reduction. |
| **Emails & receipts** → generate 50 emails | In **Inbox**, expand **Mango Leaf Cafe**. Follow the payment across three records. Open **Needs review** and compare a handwritten receipt with the suggested amount before saving. |
| **Coupon emails** → generate 3 emails | In **Savings → Coupons**, open **Original email**. Check the code, minimum order, discount cap and expiry against the source. |
| **Chat** → ask “इस महीने मैंने कितना खर्च किया?” | Compare the spoken or written answer with the monthly total on Overview. Ask a follow-up about a category. |

Processing runs in the background. Amounts vary by run. If a scan is uncertain, the message stays in **Needs review**. [Full walkthrough and sample workspace controls](docs/demo.md)

## Can I afford it?

A ₹42,000 balance can make a ₹25,000 phone look affordable. Set aside ₹12,000 for bills, ₹8,500 for essentials and ₹5,000 for savings. That leaves **₹16,500 to spend** and an **₹8,500 shortfall**.

**Compare within budget** drafts `/smartbuy Phone under ₹16500` for review. Only the item and spending limit go into that draft. **Plan savings** helps you explore waiting instead.

![Money Doctor models a 10% grocery reduction alongside an affordability check for a phone](docs/screenshots/money-tools.png)

### From a budget to a shopping decision

1. In Chat, try `/smartbuy Apple AirPods 4`. Choose a model if asked. Sarvam Cowork finds merchant links. Rupiq opens product pages in isolated Chrome sessions and checks the configured delivery PIN, product, stock, price and delivery estimate.
2. Choose **Add to wishlist** and set a target. In the sample workspace, return to **Overview → Coupon emails** and select that wishlist item to generate one matching offer.
3. Open **Savings → Wishlist**. Compare the target, last verified price and eligible coupon. If there is no verified listing, the sample coupon illustrates a purchase at your target price. It cannot establish a market price.

A search snippet cannot establish delivery. A blocked page or missing PIN confirmation leaves the price unverified. Unknown fees stay visible and incomplete totals stay out of spending projections. [Smart Buy setup and limitations](docs/smart-buy.md)

<details>
<summary><strong>Why the biggest percentage discount may not save you the most</strong></summary>

Rupiq ranks coupons using recent purchases, minimum spends, caps and expiry. In this sample, the Swiggy card estimates savings from past orders. For a specific ₹800 order, 15% gives ₹120 off because the order clears the ₹299 minimum and the discount is below the ₹150 cap.

![Four sample coupons in Savings with original emails, limits and estimated savings](docs/screenshots/coupons.png)

</details>

### Log an expense in your own words

In **Chat → Log expenses by voice or text**, select Odia and try “ଚା ପାଇଁ ୫୦ ଟଙ୍କା ଆଉ ପେଟ୍ରୋଲ ପାଇଁ ୫୦୦ ଟଙ୍କା ଖର୍ଚ୍ଚ କଲି।” That records a draft for ₹50 of tea and ₹500 of petrol. Correct it with “ପେଟ୍ରୋଲ ୪୫୦” and check the revised **₹500** total. Only **Confirm and save** writes the batch.

Check the transcript before sending. Type digits if speech recognition spells out amounts. Voice drafts cover today’s expenses. Hands-free conversation is read-only. [Chat and voice guide](docs/chat.md) · [Hindi chat screenshot](docs/screenshots/answer.png) · [Voice interface](docs/screenshots/call.png)

## How it works

**Sarvam interprets language and documents. Rupiq verifies the evidence and does the arithmetic.** Financial totals use integer paise. A model cannot supply a missing price, silently resolve an ambiguous duplicate or authorize a payment.

| Component | Responsibility |
| --- | --- |
| Sarvam Prism and Document AI | Classify messages, select source fields and read receipt images and statements. Rupiq checks amounts, dates, references and line totals. |
| Sarvam 105B | Interpret questions and corrections, request missing details and choose read-only tools. Independent reads run in parallel. |
| Saaras, Sarvam Translate and Bulbul | Transcribe speech, localize answers and speak a summary. Detailed evidence remains in the transcript. |
| Sarvam Cowork and Playwright | Discover product pages and verify merchant evidence for the configured PIN. Only verified searches are cached for ten minutes per workspace and location. |

```mermaid
flowchart LR
    A[Emails and receipts] --> B[Prism and Document AI]
    B --> C{Validate and reconcile}
    C -->|Confirmed| D[Expense ledger]
    C -->|Duplicate| E[Link existing expense]
    C -->|Uncertain| F[Review in Inbox]
    C -->|Verified coupon| G[Savings]
    D --> H[Money Doctor and chat]
    G --> I[Wishlist comparison]
    J[PIN-verified merchant pages] --> I
```

The Blazor UI calls an ASP.NET Core API. PostgreSQL stores the ledger and work queue. Orleans and background workers process documents. Aspire orchestrates the local services, including Azurite for attachments.

[Architecture](docs/architecture.md) · [AI provider policy](docs/sarvam.md#ai-provider-policy) · [Reconciliation rules](docs/demo.md#how-rupiq-avoids-counting-a-purchase-twice) · [Database](docs/database.md)

## What we verified

Two browser runs used synthetic guest data and live Sarvam APIs. These are observed examples, not accuracy benchmarks.

| Check | Result |
| --- | --- |
| Inbox and receipts | In the first workspace, 50 inbox emails and 4 coupon emails finished with 10 extracted messages, 4 coupons and 40 skipped messages after retries and review. |
| Manual confirmation | Two handwritten receipts matched the source images. Confirming ₹460 and ₹339 increased the dashboard by exactly ₹799. |
| Savings | All four coupon codes matched their source emails. The wishlist-specific offer appeared against the saved product. |
| Repeat run | In a fresh workspace, 50 emails and 3 coupon emails left only the two handwritten receipts awaiting review. Clearing generated history preserved ₹3,790.75 of inbox expenses. |
| Smart Buy | A separate live check confirmed a Galaxy S24 variant and delivery to Bengaluru 560034. Other listings lacked usable evidence. Merchant access and availability vary. |
| Automated tests | 370 passed, including 7 PostgreSQL integration cases. The suite simulates AI responses and uses an isolated database. |

## Run locally

Install the .NET 10 SDK, Aspire CLI 17, GNU Make and Docker or Podman. [Configure your Sarvam key](docs/local-development.md#3-use-your-own-sarvam-api-key) for live AI features. Smart Buy also requires Chrome on the API host and a [private Cowork agent](docs/smart-buy.md).

```sh
git clone https://github.com/gitpragyanshis/rupiq.git
cd rupiq
make doctor
make run
```

Open **web** in the Aspire dashboard once **seeder** finishes and the API and web app are healthy. Choose **Overview → Spending history** to enter the sample workspace. Manual expenses and charts work without a key.

Run `make test` for automated checks. To include the PostgreSQL cases, set `RUPIQ_TEST_POSTGRES` to an isolated, migrated test database with pgvector. [Development guide](docs/local-development.md) · [All documentation](docs/README.md)

> [!IMPORTANT]
> Personal mode has no sign-in. Keep it local. Share only a [temporary guest demo](docs/demo.md#sharing-a-temporary-demo) with synthetic data. Live AI requests consume the host’s Sarvam credits.

## Beyond the hackathon

Our goal is to help people understand yesterday’s spending and plan tomorrow’s purchases in the language they’re most comfortable using.

These are product plans. Today Rupiq uses a simulated inbox, checks merchant pages on demand and leaves checkout to the user.

**Public price tracking for Smart Buy.** Build a separate scraping service for publicly accessible product pages where automated access is permitted. Group requests across users by merchant, exact variant and delivery area. Refresh each shared observation at least once every 24 hours. Keep personal wishlists, target prices and coupons private. Merchant layouts change, inventory varies by PIN and access can fail. Respect rate limits and access restrictions, expire stale observations and recheck the selected offer before checkout.

**Payments in one place.** Bring bills and purchases into a single payment flow through authorized payment partners. Show the payee, final amount and fees before explicit approval. Match the resulting payment reference to its receipt and statement so the same purchase still appears once.

**Budget-controlled virtual cards.** Work with a regulated issuer to offer single-use virtual cards with limits set by the user. For example, someone who budgets ₹15,000 for a phone could cap the card at ₹15,000. Rupiq would match the payment to the receipt and statement so the purchase appears once.

**Opt-in bank and email imports.** Let each person choose the accounts, message types and date range they want to share. Show what was imported and why. Provide separate controls to revoke future access and delete previously imported data.

### How Rupiq could earn revenue

**Opt-in merchant offers.** People could choose to see offers for products they search for or save to a wishlist. Rupiq could earn referral fees on eligible purchases and clearly label sponsored offers. Commissions would never influence rankings or affordability advice. Personal financial records would stay out of advertising profiles.

**Optional subscription.** Keep core expense tracking, reconciliation and spending insights free. A paid plan could add family budgets, advanced financial planning, automatic price alerts and higher document-processing limits.
