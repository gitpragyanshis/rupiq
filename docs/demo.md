# Reviewer walkthrough and demo hosting

[← Rupiq](../README.md) · [Documentation](README.md)

## Try the demo

Open the shared demo link and look for **Sample data only**. Each guest starts with an empty workspace. Use sample data only. If you're running Rupiq locally, [complete setup](local-development.md#run-locally), run `make run` and open **web** in the Aspire dashboard.

### Reviewer walkthrough

1. **Choose Try live demo on Overview.** This fills an empty guest workspace with three months of spending at ₹50,000 per full month. Open a new Chat, choose Odia and select **Ask monthly total**. Compare with Overview and repeat in Hindi in a fresh chat. For custom data, choose **Overview → Spending history**, select 3 or 6 months, set monthly spending and choose a preset or randomize the percentages. Adjust the five categories to total 100%. The current month is prorated. Clearing or replacing history preserves manual, receipt and inbox transactions. Open **Chat**. Ask “What did I buy from BigBasket?” Then ask “What about the last three months?” Rupiq keeps the merchant and changes the date range. Try **Listen** or **Voice** if enabled.
2. **Choose Trace a payment on Overview** for a 50-message batch, or choose **Emails & receipts** to customize it. Enter 1–100 emails and select **Generate sample emails**. The default batch contains 50 emails, including 10 financial messages. Look for regional-language receipts, a utility bill, simulated handwritten receipts and a bank statement. Check **Skipped** to see why promotions and login codes stayed out of your expenses.
3. **Follow one café payment.** In **Extracted**, compare the café receipt, UPI confirmation and bank statement entry. They describe the same purchase. Look for **Linked to existing expense** and the inbox summary showing how much was added and how many entries were linked. Expand the group in **All** to see the source subjects and amounts. Amounts vary by batch. For example, three confirmed ₹289.25 records tied to one expense should show ₹578.50 excluded from additional spending. If fewer records appear, check **Needs review** before comparing.
4. **Check Needs review.** If a message is uncertain, inspect the original before processing it. For a receipt image, choose **Review receipt** and verify the extracted details directly in the email before saving.
5. **Test duplicate confirmation.** Once the café payment is recorded, note its amount and date. In **Add expense**, enter the same merchant, amount and date. When **Already recorded?** appears, choose **Link** for the café purchase. Check **Transactions** to verify there is still just one expense.
6. **Ask about the result.** Choose **Discuss in chat** from the inbox or ask “How much did I spend on dining this month?” Try a follow-up in another supported language.

### Inside the sample inbox

![Expanded Mango Leaf Cafe email showing a ₹229.25 dosa and ₹60 coffee recorded as a ₹289.25 dining expense](screenshots/receipt.png)

This small batch shows the receipt by itself. Use the default 50-message batch for the statement and UPI confirmation as well.

### Why simulate Gmail and Microsoft 365?

A live connection would require reviewers to sign in and grant access to a real mailbox. The simulation lets everyone try the same purchase across several emails without sharing private messages or waiting for a bill to arrive. Rupiq never connects to Gmail or Microsoft 365 and never sends email.

The simulator supplies only the messages and attachments. Every message goes to Sarvam Prism when a key is configured. Document AI reads attachments. Without a key, messages stay in **Needs review** and no expenses or coupons are imported. [Processing details](inbox.md#inbox-processing-and-matching) explain the validation steps.

### How Rupiq avoids counting a purchase twice

Rupiq checks each guest’s own expenses across inbox imports, statement rows, uploaded receipts and manual entries.

| What Rupiq finds | What happens |
| --- | --- |
| The exact same file was uploaded before | Rupiq reuses the existing bill. |
| A payment or invoice reference points to one expense and the merchant, date and amount agree | Rupiq links the new source automatically. The spending total stays the same. |
| A possible match, such as the same amount on the same day | Rupiq waits for your decision. Choose **Link** for the same purchase or **Save as a different purchase** for a genuinely separate transaction. |
| No matching expense | The purchase can be saved as a new expense after any required receipt review. |

Matching happens at the **purchase** level. If a bank statement recorded the total first, a linked receipt can fill in missing line items when they add up to that total. If the expense already has line items, Rupiq keeps them without appending a second copy.

### Start over

The web app stores a protected HTTP-only guest cookie. Refreshing keeps the workspace. **Reset sample workspace** on Overview asks for confirmation, then starts an empty sample workspace with a fresh email batch allowance. Personal data stays intact. Guests expire after 24 hours. While the demo API runs, a worker checks for expired guests every minute and removes their blobs, inbox, sources and ledger. Stopping Aspire preserves Docker volumes. Personal mode remains local and separate.

### Smart Buy and coupon emails

Choose **Overview → Coupon emails**. Pick 1–100 messages and confirm. Each workspace can queue up to 100 promotional emails independently of the transaction inbox batch limit. Scanning uses Sarvam credits. Savings refreshes while emails are processing. A coupon is saved only after Prism selects the merchant, code, percentage, minimum order, cap and expiration date and Rupiq verifies them against the email. These messages never add expenses. The simulator uses local templates and does not connect to a mailbox.

**Savings** ranks offers by recent merchant and category purchases, typical eligible savings, expiry and code. Expand the original email to review the conditions. **Mark used** removes a coupon from recommendations. **Reset sample workspace** clears the guest ledger, including its coupons. Personal workspaces never use sample codes.

In **Chat**, try these English text prompts without attaching a receipt.

- **My coupons** shows personalized picks based on the last 90 days. In chat or voice, ask “Any coupons for wireless earbuds?” in a supported language. Sarvam 105B maps the request to relevant merchants from the simulator’s catalog. Rupiq filters saved offers locally and checks expiry, redemption, minimum spend and caps. Include an amount such as ₹800 for a calculation. Merchant relevance does not confirm product availability. No embedding call is required during simulation.
- **Coupons for Swiggy ₹800** compares eligible discounts for one planned order in paise. Only the best single coupon applies.
- Type `/` and select **/smartbuy**, then enter a product and optional budget. Press Enter to search. For example, `/smartbuy Apple AirPods 4 under ₹13,000` searches only Bengaluru (Bangalore) listings and offers. The merchant must show local availability, delivery or pickup in its title or price excerpt. Confirm service to your PIN code at checkout. Rupiq compares the listed price plus verified delivery and installation charges, less one explicitly additional public coupon when the source confirms universal eligibility and any minimum is met. Percentage discounts round down to paise and respect the cap. Complete totals rank first, then partial costs, with ties resolved by source URL. A partial cost below budget does not guarantee a purchase within budget. Card, EMI, membership, exchange and other conditional terms are shown separately. Sample savings are hypothetical and cannot change the winning retailer.

Text and voice share a conversation within the same workspace and chat. With an API key, `sarvam-105b` decides whether to ask a follow-up, continue with finance tools or start shopping. The four monthly total prompts use local ledger calculations and localized text. A direct coupon query such as “Coupons for Swiggy ₹800” uses the known store and the supplied cart value. Other questions can use model credits. The planner receives the latest message, language, up to six recent questions and answer excerpts, prior filters, goal name, receipt selection status and current shopping context. It cannot access the ledger or run searches directly. Without a key, basic local spending shortcuts still work.

Smart Buy can ask one feature question before searching. Choose a feature or skip with **Show available models**. Model suggestions come from merchant titles in Bengaluru-only searches. They do not confirm price, stock or budget fit. Choosing a model starts a separate check for a local listing and its selling price. Reply by name or number, or use **Edit search** to change the product or budget. Rupiq applies budgets and calculates costs locally. Shopping evidence and amounts retain their original wording. Voice playback is limited to supported speech languages. Other replies remain available in the transcript.

### Track a purchase in Savings

1. In **Chat**, send `/smartbuy Apple AirPods 4`. Choose **Add to wishlist** within an hour of the search and enter your target price in rupees. Saving the same product again updates its target.
2. Open **Savings → Wishlist**. Each visit checks active coupon emails in this workspace against the saved merchants and prices. The best matching code replaces any public coupon in the estimate. Unknown fees stay visible. The target indicator uses only complete public totals.
3. Choose **Refresh prices** to run a new Bengaluru search. Refreshes are manual and may consume Sarvam credits. A failed search keeps the last successful price and timestamp.
4. In a sample workspace, open **Overview → Coupon emails** and select your wishlist item to generate a sample email for the leading merchant. Without a verified listing, the demo illustrates a hypothetical Amazon order at your target price. No live price is assumed. Check **Inbox** or **Savings → Coupons** to inspect the email. Mark the coupon used to remove it from matching.

Wishlist items belong to the current workspace. Resetting a sample workspace clears its wishlist. Simulations never access a mailbox or create expenses.

### Sharing a temporary demo

Install Python 3, curl and [cloudflared](https://developers.cloudflare.com/tunnel/get-started/quick-tunnels/) on your PATH. On macOS, `brew install cloudflared` installs the tunnel client.

1. In terminal 1, run `make run`. Wait for **web** and **api** to become healthy in Aspire. Try **Overview → Spending history** and check for **Sample data only**.
2. In terminal 2, run `make share` from the repository root. Leave both terminals open.
3. Copy the generated `https://…trycloudflare.com` URL from terminal 2. Each launch creates a new temporary address.
4. Press Ctrl+C in terminal 2 to stop sharing.

`make share` discovers the current HTTPS web port through Aspire. It checks that a simulated tunnel request opens the sample dashboard without a personal workspace switch. It refuses missing or ambiguous projects and unhealthy endpoints. The tunnel stops if the web health check fails. After an Aspire restart, run `make share` again.

Each browser gets a separate guest ledger. Tabs sharing a cookie share the same workspace. Use synthetic data only. Cloudflare requests always use guest workspaces. This check does not provide authentication. Never forward the Aspire dashboard, API or database.

**Credit usage:** Rupiq has no local AI request or scan quota. Anyone with the demo URL can use the host’s credits. Provider limits still apply. One inbox batch or voice conversation can trigger several paid calls. Stop sharing when the demo ends.
