# Sprint 2 Integration Contracts

These contracts define platform-independent boundaries for receipt intelligence. They live in `ProjectPantry.Core.Models.Receipts` and `ProjectPantry.Core.Services`; none of the types depend on WinUI, an OCR engine, an AI provider, or a particular upload control. Producers can be replaced with in-memory fakes using the same DTOs.

## System Boundaries

| Subsystem | Produces | Consumes |
| --- | --- | --- |
| Receipt upload and image handling | `ReceiptImageInput` with stable `ReceiptId` | `IReceiptOcrProcessor` |
| OCR processing (INT-01) | `ReceiptOcrResult` | `ReceiptImageInput`; output is consumed by parsing and retailer identification |
| Ingredient parsing/classification (INT-02) | `ReceiptIngredientEntry` collection | `ReceiptOcrResult`; reviewed entries consumed by inventory import |
| Retailer identification (INT-03) | `RetailerIdentificationResult` | `ReceiptOcrResult`; optional result consumed by inventory import/history |
| Inventory integration and purchase history (INT-04) | `ReceiptInventoryImportResult` | Reviewed entries plus optional retailer/date; writes to local SQLite |
| Review UI | Updated `ReceiptIngredientEntry` values | OCR, ingredient, and retailer outputs; passes the user's confirmation to INT-04 |

Dependency flow: upload -> OCR -> retailer identification -> parsing -> review -> inventory import. INT-02 and INT-03 both read the OCR output. INT-02 also takes INT-03's normalized name, when there is one, as an optional store that only chooses which learned aliases win. INT-04 depends on reviewed INT-02 entries and optionally INT-03 output. There is no reverse dependency from the core contracts to UI or persistence entities.

## INT-01 — OCR Output Contract

**Purpose:** Exchange engine-neutral extracted text and processing state while retaining line information useful for parsing and retailer identification.

**Producer / owner:** OCR processing subsystem, through `IReceiptOcrProcessor`.

**Consumers:** Ingredient parser (`IReceiptIngredientParser`), retailer identifier (`IRetailerIdentifier`), and review UI.

**Types:** `ReceiptImageInput`, `ReceiptOcrLine`, `ReceiptOcrStatus`, `ReceiptOcrResult`, `IReceiptOcrProcessor`.

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `ReceiptImageInput.ReceiptId` | Yes | Non-empty ID assigned by upload; retained through the pipeline. |
| `Content` | Yes | Readable stream. The caller owns/disposes it; an implementation must not retain it after extraction. |
| `ContentType` | Yes | Image media type such as `image/jpeg`; checked for `image/` prefix. |
| `FileName` | No | Source name for diagnostics only; do not treat it as trusted content. |
| `ReceiptOcrResult.ReceiptId` | Yes | Must match the input receipt. |
| `Status` | Yes | `Succeeded`, `PartiallySucceeded`, or `Failed`. |
| `Text` | Yes in successful/partial results | Full best-effort text in reading order where the engine can provide it. Failed results may use an empty string. |
| `Lines` | No | Optional ordered `ReceiptOcrLine` list. Sequence numbers are positive and unique; each line has text and optional confidence. |
| `Confidence` / line `Confidence` | No | Decimal in the inclusive 0..1 range. Null means the engine does not supply confidence; do not synthesize it. |
| `ErrorCode`, `ErrorMessage` | No | Diagnostic details; at least one required for `Failed`. Do not include credentials or raw secrets. |
| `ReviewNote` | No | A message for the review page that doesn't stop the lines being used: the prices don't add up to the printed subtotal, or why the AI reader's photo was read on this PC instead. Also allowed on `Failed`. Do not include credentials or receipt text. Added after Sprint 2 as an optional last field, so existing callers are unaffected. |
| line `Reading` | No | `ReceiptLineReading`, set only by a reader that understood a line as well as read it (`docs/sprint3/ai-receipt-reader.md`): the name, whether it's food, the quantity and the price. Shared by every printed line of one item, listed in its `PrintedLines`. It applies only while all of those lines are there, unedited and in order; otherwise INT-02 treats them like any other text. Added after Sprint 2 as an optional last field, so existing callers are unaffected. |

OCR engines differ: implementations may return text only, lines, confidence, or a partial result. Consumers must use `Text` as the common fallback and must not require `Lines` or confidence. Error information should be returned as a failed result for expected processing failures; cancellation remains cancellation.

**Example mock result:**

```csharp
var ocr = new ReceiptOcrResult(
    ReceiptId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
    Status: ReceiptOcrStatus.PartiallySucceeded,
    Text: "WALMART\nOrganic Pineapple Chunks 20 oz",
    Lines: [new(1, "WALMART", 0.98m), new(2, "Organic Pineapple Chunks 20 oz")],
    Confidence: 0.91m);
```

This has no dependency on a live OCR engine. INT-01 is upstream of INT-02 and INT-03; it has no dependency on either.

## INT-02 — Ingredient Output Contract

**Purpose:** Represent a purchased product line and its optional mapping to the generalized pantry ingredient as separate values.

**Producer / owner:** Ingredient parsing/classification subsystem, through `IReceiptIngredientParser`.

**Consumers:** Receipt review UI and `IReceiptInventoryImporter` (INT-04).

**Types:** `ReceiptIngredientEntry`, `ReceiptIngredientStatus`, `MeasurementUnit`, `IReceiptIngredientParser`.

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `EntryId` | Yes | Non-empty stable ID for this receipt line, retained through review/correction; unique within an import. |
| `ReceiptDescription` | Yes | Original OCR/product description. |
| `Status` | Yes | `Classified`, `Uncertain`, `Unresolved`, `NonFood`, or `UserCorrected`. |
| `IngredientName` | Conditional | Generalized pantry name, not the receipt product name. Required for `Classified` and `UserCorrected`; max 100 chars to fit `IngredientEntity.Name`. Null for unresolved/non-food lines. |
| `SuggestedIngredientName` | No | Original machine suggestion, useful to show what the user changed. |
| `Quantity` and `Unit` | Optional pair | Both present or both absent. Quantity must be positive. Units reuse existing `MeasurementUnit`; no inferred default/count is allowed. |
| `ProductIdentifier` | No | SKU/UPC/line identifier when the source supplies one. |
| `OcrLineSequenceNumber` | No | Positive source line number to trace the parsed item back to INT-01. |
| `ClassificationConfidence` | No | Decimal 0..1; null when unavailable. |
| `IncludeInInventory` | Yes (default false) | User/review decision to add stock. Allowed only for `Classified` or `UserCorrected` entries. |
| `ExpirationDate` | No | `DateOnly`; null when unknown. Entered per line on the review page, since receipts don't print one. Copied to the new inventory row; not stored in purchase history. Added after Sprint 2 as an optional field, so existing callers are unaffected. |
| `MatchKind` | No | `IngredientMatchKind`: how the line got its ingredient. `Learned` means the user confirmed or corrected this printed line on an earlier import, and the review page shows that instead of a match percentage. `AiReader` means the AI receipt reader named the line from the photo, and the review page shows "Read by AI". Both set `ClassificationConfidence` to 1, which means only that no confirmation is needed. A learned name beats the AI's. Null on entries not built by the parser. Added as the last optional field, so existing callers are unaffected. |

An entry is invalid when its required values, quantity/unit pair, status/name relationship, confidence range, or inventory selection rules fail. A user correction uses `Status = UserCorrected`, puts the chosen pantry name in `IngredientName`, and may keep the original model suggestion in `SuggestedIngredientName`. `Uncertain`, `Unresolved`, and `NonFood` lines remain representable and may be recorded in purchase history, but cannot add pantry stock unless the user resolves them into `UserCorrected` first. Multiple `EntryId`s may have the same `IngredientName`; do not aggregate away distinct purchased lines.

**Example:**

```csharp
var pineapple = new ReceiptIngredientEntry(
    EntryId: Guid.Parse("22222222-2222-2222-2222-222222222222"),
    ReceiptDescription: "Organic Pineapple Chunks, 20 oz",
    Status: ReceiptIngredientStatus.Classified,
    IngredientName: "Pineapple",
    Quantity: 20m,
    Unit: MeasurementUnit.Ounce,
    OcrLineSequenceNumber: 2,
    ClassificationConfidence: 0.94m,
    IncludeInInventory: true);
```

A mock parser may return entries directly without OCR infrastructure. INT-02 consumes INT-01 output and produces the reviewed data consumed by INT-04. `ParseAsync(ocrResult, store, cancellationToken)` takes the INT-03 normalized name as an optional store, used only to prefer that store's learned aliases. With no store (`null`, because the retailer wasn't identified or identification failed), parsing works the same and uses aliases learned anywhere.

## INT-03 — Retailer Output Contract

**Purpose:** Report a normalized retailer independently of the purchase itself; retailer failure must not stop parsing/import.

**Producer / owner:** Retailer identification subsystem, through `IRetailerIdentifier`.

**Consumers:** Review UI and optional retailer fields in `IReceiptInventoryImporter` / purchase history.

**Types:** `RetailerIdentificationStatus`, `RetailerIdentificationResult`, `IRetailerIdentifier`.

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `Status` | Yes | `Identified`, `Unrecognized`, or `Failed`. |
| `NormalizedName` | Conditional | Required only for `Identified`, e.g. `Walmart`; null for unknown/failed results. Trim and normalize consistently before returning. |
| `OriginalText` | No | Receipt text as seen by OCR, for review/debugging. |
| `Confidence` | No | Decimal 0..1; null if unavailable. |
| `ErrorCode`, `ErrorMessage` | No | At least one required for `Failed`; `Unrecognized` is a normal non-error outcome. |

An unknown retailer is represented as `Unrecognized`, not an exception or a fabricated name. PantryPal currently has no retailer entity or retailer ID, so the optional retailer identifier is intentionally omitted. The importer records the normalized retailer name as nullable text in purchase history. If a future schema introduces retailer rows, identity matching and a unique normalized name constraint belong there; repeated `Walmart` detections must not create duplicate retailer records.

**Example mock result:**

```csharp
var retailer = new RetailerIdentificationResult(
    RetailerIdentificationStatus.Identified,
    NormalizedName: "Walmart",
    OriginalText: "WALMART SUPERCENTER #1234",
    Confidence: 0.97m);

var unknown = new RetailerIdentificationResult(
    RetailerIdentificationStatus.Unrecognized,
    OriginalText: "LOCAL MARKET");
```

INT-03 consumes INT-01 output and optionally supplies INT-02 (the store for learned aliases) and INT-04. It has no dependency on INT-02 or purchase history storage.

## INT-04 — Inventory Import Contract

**Purpose:** Accept reviewed receipt data, create stock rows only where valid and selected, and preserve every purchased line in history as one idempotent local import.

**Producer / owner:** Review UI creates `ReceiptInventoryImportRequest`; inventory integration owns `IReceiptInventoryImporter` and produces the result. The importer—not the view model—coordinates SQLite writes.

**Consumers:** Review UI for confirmation/result display; inventory/purchase-history views in later work.

**Types:** `ReceiptInventoryImportRequest`, `InventoryImportAction`, `InventoryImportChange`, `PurchaseHistoryRecord`, `ReceiptInventoryImportStatus`, `ReceiptImportIssue`, `ReceiptInventoryImportResult`, `IReceiptInventoryImporter`.

| Type / field | Required? | Meaning / validation |
| --- | --- | --- |
| `ImportId` | Yes | Non-empty idempotency key. Reuse it for retries of the same logical reviewed import. |
| `ReceiptId` | Yes | Non-empty link to the source receipt. |
| `Entries` | Yes | At least one entry; valid INT-02 entries with unique `EntryId`s. An entry's `ExpirationDate` must not be before `PurchaseDate` when both are present. |
| `PurchaseDate` | No | `DateOnly`; null when unknown. The review page starts it at today and lets the user change or clear it. It refuses a future date before calling the importer. |
| `Retailer` | No | Valid INT-03 result; unknown and absent retailers are both accepted. |
| `InventoryChanges` | Result | One outcome for each applicable line: new row, history-only because quantity is absent, not selected, or unresolved/non-food. |
| `PurchaseHistoryRecords` | Result | One record per receipt line, retaining original description, optional normalized ingredient/product/quantity/unit/date/retailer, and classification status. |
| `IngredientId`, `InventoryItemId` | No | Optional persistence links on a history record. Set when an existing/created ingredient or corresponding imported stock row is available; otherwise null. |
| `OcrLineSequenceNumber` | No | Optional INT-01 line number used to preserve the product order from the receipt. Null for records without OCR line data. |
| `Issues` | Result | Validation, persistence, or idempotency details; identify a line where relevant. Validation and idempotency text is written for developers and quotes entry IDs, so the review page logs it. A `PersistenceError` message is safe to show; the exception itself goes to the log, never into an issue. |
| `Status` | Result | `Imported`, `AlreadyImported`, `ValidationFailed`, `IdempotencyConflict`, or `Failed`. |

Validation failure makes no database changes and returns `ValidationFailed` with issues. An unexpected storage failure returns `Failed`; it must roll back all writes. A request with null quantity/unit can still create purchase history, but cannot add current pantry stock. A line not selected for stock or unresolved/non-food similarly stays out of inventory. Missing retailer/date do not block history.

**Inventory matching and non-overwrite rule:** Match `IngredientName` to `IngredientEntity.Name` by same name: ignoring case, outer whitespace, plurals, punctuation and spacing (`IngredientNameMatcher.MatchSameName`), so "chicken breasts" is the existing "Chicken Breast". Do not fuzzy-match or merge different names: misspellings are not tolerated here, because nobody reviews the result. The matched spelling is what history and inventory record, and two spellings on one receipt resolve to the first. Reuse an existing ingredient row without changing its category, default unit, or other details. If no ingredient exists, the import adapter may create the minimal ingredient row for the selected normalized name, subject to the existing unique-name constraint. Create a new `InventoryItemEntity` row for each selected receipt line with known quantity and unit, using purchase date, expiration date and normalized retailer name when present; do not merge into or overwrite existing inventory rows. This preserves separate purchases and avoids silently changing existing inventory details. The current persistence entity stores quantity as `double`, while domain-facing models and this contract use `decimal`; the adapter must perform a checked/range-validated conversion at that boundary.

**Atomicity and idempotency:** Current repositories open independent contexts and the schema has no purchase-history table or import ledger, so their methods alone cannot implement this contract safely. INT-04 must use one SQLite/EF Core context and transaction to commit ingredient resolution/creation, new inventory rows, purchase-history rows, and an import ledger together. The Sprint 2 persistence work must add the minimal purchase-history and import-ledger schema (migration). Enforce a unique key on `ImportId` and unique `(ImportId, EntryId)` history rows. Store a deterministic fingerprint of the canonical request (receipt ID, purchase date, retailer result, and sorted reviewed entries). Same `ImportId` plus same fingerprint returns `AlreadyImported` without adding rows or quantities; same ID with a different fingerprint returns `IdempotencyConflict` without writes. A transaction rollback leaves no ledger marker, so a genuine retry can safely try again. Do not use a new ID per retry.

**Learned aliases:** the same transaction saves one alias per line where `IngredientClassificationPolicy.IsUserNameDecision` is true, under the matched spelling and the identified retailer's normalized name (no store otherwise). A rollback or an `AlreadyImported` result learns nothing. `ReceiptInventoryImporter`'s new `IAliasRepository` constructor parameter is optional and last.

**Consolidated stock:** a line added to the pantry joins the existing inventory row with the same ingredient, unit, storage location and expiration date (`InventoryRowUpdated`), and gets a row of its own otherwise (`InventoryRowCreated`). The expiration date is part of the match because one row carries one date. `InventoryRepository.GetAllAsync` merges rows by the same rule, so rows that match after a manual edit are combined too. Purchase history keeps one row per receipt line either way.

**One import per receipt:** a `ReceiptId` already in the ledger also returns `AlreadyImported` under a new `ImportId`, without writing anything. So does a receipt with the same retailer, purchase date and lines as one already imported, which is how a second scan of the same paper receipt arrives; the ledger fingerprint is computed from those and holds no IDs. Buying the same things on another day is a new receipt. The `ImportId` checks run first, so reusing an `ImportId` with different data is still `IdempotencyConflict`. This covers the review page being recreated for the same receipt, for example by going Back from the confirmation page. `IReceiptInventoryImporter.IsReceiptImportedAsync(receiptId)` lets the review page find this out when it opens and disable Approve. The ledger's `ReceiptId` index stays non-unique on purpose: databases from before this rule can hold the duplicates it now prevents, and a unique index would make their migration fail. The check runs inside the import transaction, so it is still race-free. Scanning the same photo again creates a new `ReceiptId`, so this does not detect that case.

`ReceiptInventoryImporter` writes the purchase-history rows itself, in the same context and transaction as the inventory rows and the import ledger. `IPurchaseHistoryRepository` only reads them; its earlier `StageImportAsync` and `SaveImportAsync` methods had no caller and were removed. The purchase-history table enforces unique `(ImportId, EntryId)` records and optional foreign keys to ingredient and inventory rows; deleting a linked row nulls that link without deleting historical details.

Supplier tracking uses the INT-03 normalized retailer name stored on each `PurchaseHistoryRecord`; there is no separate supplier entity or table. `IPurchaseHistoryRepository` provides retailer-name lookup (trimmed, case-insensitive), distinct known retailer names, purchases by retailer, and the most recent retailer for a linked ingredient. Missing/unrecognized retailer names remain null and are excluded from known-retailer lookup; a particular ingredient may have purchases from multiple retailers.

The receipt-history UI groups persisted purchase-history rows by `(ReceiptId, ImportId)` and shows only metadata available on those rows. Distinct imports sharing a receipt ID can only come from before the one-import-per-receipt rule, and are shown separately. Optional OCR sequence numbers preserve receipt item order; rows without one sort after sequenced items. A receipt date is shown when exactly one known date exists, even if some lines have no date. There is currently no receipt-level import-status record or persisted image path, so status indicators and receipt-image previews are intentionally omitted.

**Example request:**

```csharp
var request = new ReceiptInventoryImportRequest(
    ImportId: Guid.Parse("33333333-3333-3333-3333-333333333333"),
    ReceiptId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
    Entries: [pineapple],
    PurchaseDate: new DateOnly(2026, 10, 12),
    Retailer: retailer);
```

`ReceiptContractValidation.ValidateImportRequest(request)` should return no errors for the examples above. The importer can be tested with a fake `IReceiptInventoryImporter` at the UI boundary and with temporary SQLite integration tests for its transaction, exact-name matching, and retry guarantees. INT-04 consumes reviewed INT-02 entries and optional INT-03 output; it does not consume WinUI types or OCR engine objects.

## Validation and Error Handling Summary

`ReceiptContractValidation` provides deterministic checks for upload input, OCR results, ingredient entries, retailer results, and import requests. It is intended to make mock-based developer tests straightforward, not to replace persistence constraints. Service implementations should validate at their boundary and return typed failed/validation results for expected failures; honor cancellation tokens. Do not put API keys, image bytes, or unrelated user settings in DTOs, history rows, or error logs.

## Team Decisions Before Implementation

1. Agree whether selected receipt lines with a missing quantity are always history-only, as this contract defines, or whether the review UI should permit the user to explicitly enter a quantity.
2. Agree on the normalization policy for generalized ingredient and retailer names. Trim, case, plurals, punctuation and spacing are now specified for ingredient names at import; synonym and fuzzy matching at import are not.
3. Confirm whether creating a missing ingredient with only its normalized name is acceptable or should require a separate user-confirmed ingredient creation step.
4. Assign the Sprint 2 migration owner for purchase-history/import-ledger tables and implement the transaction-backed importer; the existing repository API and schema do not yet supply those capabilities.
5. Confirm `MeasurementUnit` is sufficient for receipt/package quantities in Sprint 2 and define conversions separately. No conversion should be inferred during import.
