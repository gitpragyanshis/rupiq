# Inbox and receipt processing

[← Rupiq](../README.md) · [Documentation](README.md)

## Configure the demo inbox

Edit the existing `Demo` section in `src/Rupiq.Api/appsettings.json` (see the [example](../src/Rupiq.Api/appsettings.example.json)) and restart the API. Changes apply to new batches.

```json
{
  "Demo": {
    "MaxInboxBatches": 2,
    "Inbox": {
      "EmailCount": 50,
      "FinancialEmailCount": 10
    }
  }
}
```

- `EmailCount` sets the default batch size (1–100). A custom count scales the financial share proportionally, with at least one financial email when enabled. Set it to 100 and keep `FinancialEmailCount` at 10 for 90 unrelated messages.
- `FinancialEmailCount` is included in the total (0 through `EmailCount`). The default ten are a café receipt, a PDF bank statement, a regional shop receipt, a utility bill, two simulated handwritten receipt images, a UPI confirmation and shop receipts in Kannada, Hindi and Telugu. Smaller counts take the first messages in this list. Larger counts add transit receipts.
- Every email, including a newsletter or an OTP, needs a Prism decision. Start with a small count to limit credit usage.

## Inbox processing and matching

```mermaid
flowchart TD
    Mail[Simulated email] --> Type{Sarvam Prism}
    Type -->|Unrelated| Skip[Skipped]
    Type -->|Coupon| Terms[Validate selected terms and save to Savings]
    Type -->|Text receipt| Parse[Validate payment fields and item totals]
    Type -->|Statement PDF| Rows[Document AI extracts rows and Rupiq verifies debit totals]
    Type -->|Receipt image| Receipt[Document AI extracts receipt for review]
    Type -->|Unavailable or uncertain| Review[Needs review]
    Upload[Manual receipt upload] --> Receipt
    Receipt --> Match{Reconcile per workspace}
    Parse --> Match
    Rows --> Match
    Entry[Manual expense] --> Match
    Match -->|Confirmed reference| Link[Link to existing expense]
    Match -->|Possible match| Confirm[Link or confirm a distinct purchase]
    Match -->|New| Save[Save expense]
```

- Rupiq normalizes regional digits and builds candidate values from the email text. [Sarvam Prism](https://docs.sarvam.ai/api/token-factory/models/sarvam-prism) selects the document type, category and fields from those choices. Unknown, missing or low-confidence required fields block automatic import. Text extraction currently supports the sample inbox formats.
- The bank email gives a debit count and total. Only the PDF contains the statement rows. Rupiq checks Document AI results against the summary, excludes credits, transfers and refunds, and asks Prism to categorize purchases. Receipt images use the same Document AI workflow as uploads.
- Configure a key and select **Retry scan** in Inbox to reprocess an unavailable message. This runs extraction again. Check `inbox_emails.metadata` for the classification and confidence scores. Earlier imports are unchanged.
- Set `Demo.MaxInboxBatches` in the API settings (default 2 per workspace, range 0–10) and `Sarvam.ConfidenceThresholds.PrismInbox` (default 0.70).
- Identical files reuse the existing bill by SHA-256 per user. A unique payment or invoice reference with matching merchant, date and amount links automatically. Conflicting references, equal amounts on the same day, or similar merchants with the same amount up to three days apart can require review. A PostgreSQL transaction lock serializes writes per user. Only booked expenses feed dashboard and chat totals.

### Reconciliation order

[Reconciliation](../src/Rupiq.Api/Reconciliation.cs) loads candidates from the active ledger. Manual entries, reviewed bills and inbox purchases all use the same [chain of responsibility](../src/Rupiq.Api/Reconciliation/ReconciliationChain.cs). The first handler that returns a decision stops the chain.

1. **Exact reference** links a single referenced expense when the merchant, date and amount agree. This takes precedence over a manual choice. Multiple records pointing to one expense still count as one reference match.
2. **Explicit choice** links a selected candidate or accepts a distinct purchase. An ID outside the candidate list stops the request without a write.
3. **Possible duplicate** sends any remaining candidates for review. A similar name or matching amount alone cannot authorize a link.

With no decision and no candidates, Rupiq creates a new expense. Only the caller applies the decision under the ledger lock. The handlers do no I/O and never call a model. File reuse is a separate upload check before transaction details are available.

## Receipt processing

1. [Configure the API key](local-development.md#3-use-your-own-sarvam-api-key) for automatic extraction, or choose manual entry after uploading.
2. Open **Chat** or **Ask Rupiq**. Attachments are optional. Drop or select a JPEG, PNG or unlocked PDF (10 MB maximum, up to five pages). On mobile, you can also take a photo. For handwritten slips, include all four corners, select handwriting and optionally choose the language. Review the attachment and press **Send**.
3. After local file validation and duplicate checks, by default each new upload automatically goes to [Sarvam Document AI](https://docs.sarvam.ai/doc-ai/extract/configuration) when a key is configured. Both profiles can incur charges, including for unrelated documents. Select **Handwritten bill** before uploading for advanced mode. Otherwise the scan uses basic mode. Use **Add expense** to skip scanning.
4. Document AI returns the document type and purchase details. When a recognized bill has a merchant and no consistent category in your history, [Sarvam Prism](https://docs.sarvam.ai/api/token-factory/models/sarvam-prism) receives only the extracted merchant and short purchase description for categorization. If the prediction is uncertain, choose the category yourself.
5. Verify the merchant, purchase date, category and INR total, especially handwritten digits. Correct any errors and confirm to create the expense. A consistent previous category for the same merchant takes precedence over the suggested category. Failed reads can be retried or entered manually.

The private `receipts` container in Aspire’s persistent Azurite volume stores originals at `{profileId}/{yyyy}/{MM}/{billId}/original.{ext}`. PostgreSQL stores processing state and extracted fields in `bills`. Exact duplicate uploads reuse the same bill within a profile. Discarding a draft removes its file and row asynchronously. Documents classified as unrelated are removed and leave a rejection record. Confirmed originals remain available. Keep personal data local and never expose the API or Aspire dashboard.

## Optional pre-scan

Set `EnableClefPreScan` to `true` inside the existing `Sarvam` section in `src/Rupiq.Api/appsettings.json` and restart the API. The default is `false`. Both profiles use this setting and the same API key.

When enabled, [Clef](https://docs.sarvam.ai/api/token-factory/models/clef) receives a JPEG preview of the first page through Sarvam Decisions. By default, bills at 70% probability or higher proceed to Document AI. Clearly unrelated images at 95% or higher are rejected and removed. Other results, including apparently unrelated PDFs, require confirmation before extraction. Screening errors pause processing for retry or manual entry. Screening adds a paid decision call, so savings depend on how often it avoids extraction.

Set `Sarvam.ConfidenceThresholds` in the API settings using the [example](../src/Rupiq.Api/appsettings.example.json) and restart the API. Values are inclusive probabilities from 0 to 1. `ClefAccept` (0.70) controls automatic extraction for predicted bills. `ClefReject` (0.95) controls automatic rejection for predicted unrelated images. `PrismCategory` (0.70) controls category suggestions even when Clef is off. Missing values use defaults. Invalid values stop startup.
