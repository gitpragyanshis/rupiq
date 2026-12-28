# Chat, voice and agent workflows

[← Rupiq](../README.md) · [Documentation](README.md)

## Chat

Open **Ask Rupiq** to type a question or attach one optional JPG, PNG or PDF. Press Enter to send or Shift+Enter for a new line. A receipt requires review and confirmation before saving. Chat history lasts for the current interactive session and clears on reload.

### Ask in your language

**Chat → Speak** records a single message for review. **Chat → Voice** continues the active chat hands-free. Both require a configured API key.

Set `Sarvam.ApiKey` in the ignored API settings and restart. Open **Chat** and choose **Auto-detect** or a language. The browser remembers the selection, and you can change it between questions. If detection struggles with a short or mixed-language question, select the language explicitly.

Auto-detect uses [Saaras language detection](https://docs.sarvam.ai/api/api-guides-tutorials/speech-to-text/realtime-streaming) across 23 spoken input languages. If the transcript is tagged English or has no recognized language, Rupiq checks it with [Sarvam text detection](https://docs.sarvam.ai/api-reference/text/identify-language) to catch Indian languages written in Latin letters. This second check supports the 11 playback languages and counts as one AI request. Manual selections bypass detection. For the other 12 languages, choose the language explicitly for typed messages.

1. Type a question such as “मैंने इस महीने कितना खर्च किया?” or tap **Speak**. Microphone access requires HTTPS or localhost and browser permission. On a phone connecting to another computer, use a trusted HTTPS address.
2. Tap **Stop** to transcribe, or **Cancel** to discard. Recording stops automatically after 28 seconds. Review and edit the transcript before tapping **Send**.
3. Tap **Listen** on a supported reply. Use the audio controls to pause or replay. Replies over 2,500 characters stay in text. Without an API key, basic English spending questions still work.

| Capability | Languages |
| --- | --- |
| Text, voice input and spoken replies | Bengali, English, Gujarati, Hindi, Kannada, Malayalam, Marathi, Odia, Punjabi, Tamil, Telugu |
| Text and voice input with written replies | Assamese, Bodo, Dogri, Kashmiri, Konkani, Maithili, Manipuri, Nepali, Sanskrit, Santali, Sindhi, Urdu |

[Saaras v4](https://docs.sarvam.ai/api/api-guides-tutorials/models/saaras) transcribes audio. [Text language detection](https://docs.sarvam.ai/api-reference/text/identify-language) and [Sarvam Translate v1](https://docs.sarvam.ai/api-reference/text/translate-text) bridge non-English questions to the English tools. [Sarvam 105B](https://docs.sarvam.ai/api/token-factory/models/sarvam-105b) handles routing and coaching. For the 11 playback languages, common spending reports combine a locally selected caption with ledger facts. Sarvam Translate localizes non-English captions separately. If the translation introduces figures or fails validation, Rupiq keeps the original English report. Receipt items use recorded labels or their stored aliases. Totals, purchase amounts and comparisons are calculated in .NET. Dates and counts in the calendar footer stay on screen during playback. Other reports and text-only languages use translated headings with locally formatted figures. [Bulbul v4 Flash](https://docs.sarvam.ai/api/api-guides-tutorials/models/bulbul) provides playback in 11 languages.

Voice and translation requests can incur charges. Audio goes to the provider for transcription and the requested reply, including any financial details, goes for speech synthesis. Rupiq does not save audio to PostgreSQL or blob storage. Use synthetic data for the demo.

### Find receipt items

Ask “What did I buy at Myntra this month?” and then “How much for socks?” If the report includes both ankle socks and cotton socks, choose one to narrow the total. You can switch languages or use voice in the same chat.

Sarvam 105B matches the follow-up to a displayed item by name, translation or transliteration. Rupiq checks the selection and sums matching receipt lines in paise within the original merchant, category and date filters. Purchases without line items cannot contribute to an item total. This lookup needs no vector index.

Start a fresh simulated inbox batch. In the first batch, look for **ସାହୁ ଷ୍ଟୋର** (Sahu Store). Its receipt includes rice (₹450), milk (₹80.50) and mustard oil (₹320). The purchase is dated yesterday. If today is the first of a month, look in the previous month. **Transactions** lets you search by merchant, category, product name or an available English product alias. Expand a receipt to see its items.

Try these questions in chat or voice.

- “What did I buy from BigBasket?” then “Show me the last three months.”
- “What did we buy from Sahu Store last month?” then “What about this month?”
- “How much did we spend on milk at Sahu Store this month?”
- “How much did I spend on rice in the last three months?”

The API resolves periods from the server date. Spending and purchase questions without dates cover the first day of the previous calendar month through today. For example, on 25 December the default window is 1 November through 25 December. Explicit dates take priority. Monthly budgets still use the current month. Last month means the previous calendar month. Last three months includes the current month through today and the two preceding months. Last seven days includes today. If the requested period has no match, Rupiq can show a separate latest match from the past year. A suggested match outside the period never contributes to the requested total.

For uploaded files, Document AI extracts names and printed line totals. For simulated text receipts Prism selects the item lines from the message and Rupiq validates the printed amounts. Only complete sets of positive INR line amounts that reconcile exactly to the receipt total are used. A discount, unclear line or separately listed tax can prevent itemization. Non-itemized transactions still count towards spending, but Rupiq cannot identify their products. Previously imported personal receipts keep their original details.

Choose **Generate history** to create three or six months of sample expenses. Eligible transactions include itemized purchases for chat questions.

Ask about a merchant to see repeat purchases grouped by product. With complete item data, the spoken summary highlights the leading products and the total. The on-screen breakdown shows the individual product totals. Rupiq calculates amounts locally using only the current user's transactions.

Receipt lines use the existing PostgreSQL JSONB metadata on bills, transaction sources and expenses. A linked receipt can fill in missing items on an existing expense. Spending queries read the expense once per user, regardless of how many sources are linked. No schema migration is required.

### Try a savings plan

In **Chat** or a hands-free call, try “Help me save for a camera”, then “₹60,000”, “12 months” and “I already saved ₹12,000”. The monthly target becomes ₹4,000. Rupiq rounds the required contribution up to a whole paisa. The suggested cuts use up to 20% each of last month’s dining and shopping, starting with the larger category. A gap means those example cuts alone would take longer. The plan does not move funds or save a budget to your account.

| Ask | What happens |
| --- | --- |
| “How much did I spend at Sahu Store?” | If local matching fails, Rupiq can send the requested name to Sarvam 105B for alternative spellings. Only a unique exact normalized match is accepted from those suggestions. |
| “Show me my recent grocery purchases” | Purchases appear newest first by spending date, up to 20 per request. |
| “How much did I spend on groceries?” then “How does that compare to last month?” | Compares the same number of days in each month, capped at the shorter month. “What about last month?” asks for the full prior month. |
| “How can I reduce that by 20%?” | Shows the reduction, remaining budget and, for monthly spending, what repeating that same saving twelve times would yield. |
| “My grocery budget is ₹10,000” | Checks this month’s spending against the cap. |

The API scopes all ledger queries and conversation context to the server-selected user. Each workspace and thread pair has a PostgreSQL-backed Orleans `ConversationGrain`. Typed and spoken turns share filters, item labels, the last language, goal details, pending clarifications and Smart Buy choices. Completed replies update this context after streaming. The same thread can resume after an API restart for up to 30 minutes of inactivity. The grain does not archive the full transcript. Reloading the web page can start a fresh session, and **New chat** always starts a separate thread. In automatic mode, Latin-script follow-ups of up to eight words keep the previous Indian reply language. To switch languages, select a language explicitly or type in its native script. Model routing and translations can vary. Financial calculations run locally in .NET using paise. Check the dates, merchant and goal inputs before relying on a result.

### Hands-free conversations

Start the stack through Aspire so the web server receives the internal API address. Open **Chat → Voice**, choose a spoken language or automatic detection, and tap **Start conversation**. Allow microphone access over HTTPS or localhost. Try “What was my biggest purchase?” and then “What about last month?”

- Pause briefly to send your question. The app reads the reply aloud and listens again automatically. Speak over the reply or tap **Interrupt** to stop it. Headphones help prevent speaker echo.
- **Mute** disables the microphone track and cancels the current turn. **End call** releases the microphone. Leaving the page or hiding the tab closes the call. A call also pauses after 45 seconds idle or five minutes total. Each spoken question is limited to 28 seconds.
- Expand **Transcript** to read the conversation. Calls use the active thread’s last six exchanges and any selected saved or reviewable receipt. Completed voice answers appear in chat even if you interrupt playback. Unsent drafts and staged files stay in the composer. Closing and reopening a call in the same chat retains context.
- The selector lists the 11 playback languages above. If automatic detection returns another supported language, the response appears in writing. Switch to chat if the network is unreliable or the browser cannot use AudioWorklet.

The browser detects speech locally and streams mono 16 kHz PCM through a same-origin WebSocket. The API connects to [Saaras realtime](https://docs.sarvam.ai/api/api-guides-tutorials/speech-to-text/realtime-streaming) and displays partial transcripts. Only a final question reaches the spending tools. The spoken answer is then synthesized using [Bulbul v4 Flash HTTP streaming](https://docs.sarvam.ai/api-reference/text-to-speech/convert-stream). The API key stays on the server.

### Spending questions

Common questions work without a key. Try “What was my biggest purchase?” followed by “What about last month?” or “How much did I spend on dining in November?” The API uses the server calendar and includes both ends of a date range. Only saved expenses count. A selected receipt is shown separately until confirmed.

### Conversation agents and read-only tools

Ask “Compare AirPods 4 offers, check my coupons and show how the purchase would affect my spending this month.” Chat and voice use the same planner. Sarvam 105B selects one primary read and can name up to four additional reads in `also`. Rupiq validates the whole plan before running it. The five reads are:

| Tool | Result |
| --- | --- |
| search_products | Listings for the configured delivery PIN for one product, or a question to narrow the search |
| compare_offers | Verified totals, missing fees and separate conditional offers using the same lookup |
| search_coupons | Saved offers from the active workspace with local eligibility checks |
| get_wishlist | Ten most recent targets and last checked prices, without refreshing or saving |
| get_spending_insights | Current-month spending, potential savings and the impact of a confirmed purchase total |

A plan makes at most one live product lookup. Unverified fees and simulated coupons never reduce projected spending. Spending records alone cannot establish affordability. Selected receipt questions stay in the receipt flow. Speech uses a short summary for combined answers. The transcript retains the detailed evidence.

#### Execution order and Aspire traces

[ConversationWorkflow.cs](../src/Rupiq.Api/Workflows/ConversationWorkflow.cs) builds a Microsoft Agent Framework workflow for each chat or voice turn. The graph branches after routing. A clarification ends the current turn and the next reply resumes from thread state.

```mermaid
flowchart LR
    Route --> Reply
    Route --> Spending
    Route --> Reads
    Reads --> Products & Coupons & Wishlist & History
    Products & Coupons & Wishlist & History --> Join
    Join --> Compose
```

Required reads overlap. Each database branch opens its own EF Core context. Unused branches acknowledge the join without touching a database or a provider. Coupon ranking and spending analysis share the same history. The join waits for all inputs and releases one result for comparison and composition. An unexpected read failure stops composition. When a live listing is unavailable, the shopping tool reports that explicitly and omits the unverified purchase from projections.

The planner accepts a bounded batch of read calls or a single call with related reads in `also`. Chat streams a temporary local summary while web research runs. Voice shows that preview as a caption. Only the final response enters conversation history and speech playback. Verified searches are cached in memory for ten minutes per workspace, agent, city, product and date. Wishlist refresh skips the cache. The original check time stays visible. The `rupiq.search.*` trace tags show cache status and counts of search results, merchant sources, local evidence, candidates and verified listings.

Run **make run**, ask a combined question and open **Aspire → Traces**. Choose the API request and expand **workflow.conversation**. Voice turns appear under the WebSocket request. Look for **workflow.route**, agent spans such as **agent.conversation_planner**, overlapping **tool.** spans and **workflow.compose**. Individual paths show only the operations they use. These spans use the **Rupiq.Workflows** source, with fixed names and no question text, account IDs, coupon codes, prices or response bodies. The conversation span covers execution up to handing off the response stream, excluding subsequent audio playback.

- [AI agents](../src/Rupiq.AI/Agents) define planning, product discovery and financial routing.
- [AI tools](../src/Rupiq.AI/Tools) define the read schemas, validation, Sarvam client and spending functions.
- [API agents](../src/Rupiq.Api/Agents) coordinate chat, voice and thread state.
- [API tools](../src/Rupiq.Api/Tools) execute workspace reads and compose deterministic results. [Shopping](../src/Rupiq.Api/Shopping) holds the search verifier, cost rules and persistence.

For other questions, set `Sarvam.ApiKey` in the API settings. Microsoft Agent Framework uses [Sarvam 105B tool calling](https://docs.sarvam.ai/api/token-factory/chat-completions) to select a single read-only operation. Try “Compare my grocery spending in October and November”, “Show my five biggest purchases this year” or “Which merchants do I visit most often?” Recurring merchants means purchases in at least two distinct months, which can include ordinary repeat purchases.

The API binds queries to the active personal or demo user ID. It checks receipt ownership independently. The browser and model cannot choose the user ID. Local .NET code filters and ranks expenses, sums integer paise, compares periods and formats INR. A financial tool returns its answer directly. The model receives the question, up to six previous exchanges (which can contain amounts), the date and whether a receipt is selected. Qualitative coaching uses a separate streaming Sarvam 105B Conversations call with the question and up to three top category names. Rupiq buffers coaching output before display and rejects numeric claims, currency symbols and links. Complete budget and percentage inputs go directly to the local calculator. When a model selects a financial tool, nonzero inputs must be present in the user’s message. A chat question sent during scanning waits in the current session until receipt details are available.
