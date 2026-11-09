# Ingredient Classification: ING-01 to ING-09 and UI-08

**Status:** implemented and tested. The flow runs as: **Import Receipt → Scan receipt → (edit text) → Classify ingredients → Check your ingredients → Continue to import**. The last step lands on the import review page, which doesn't use the classified entries yet (see "Handoffs needed").

This work implements the INT-02 contract (`IReceiptIngredientParser`). It turns an INT-01 `ReceiptOcrResult` into one `ReceiptIngredientEntry` per purchased line. It also adds the review screen (UI-08), where the user reviews every classification and corrects the ingredient, quantity, unit or non-food call before import.

| Ticket | Scope | Delivered by |
|---|---|---|
| ING-01 | Extract line items from the receipt | `ReceiptLineExtractor` |
| ING-02 | Remove non-product entries | `NonProductLineFilter` |
| ING-03 | Normalize product names | `ProductNameNormalizer` |
| ING-04 | Parse quantities when available | `ReceiptQuantityParser` |
| ING-05 | Ingredient classification service | `ReceiptIngredientParser` (the `IReceiptIngredientParser` implementation) |
| ING-06 | Map products to pantry ingredients | `IIngredientClassifier`, `RuleBasedIngredientClassifier` |
| ING-07 | Ingredient alias dictionary | `IngredientAliasDictionary` |
| ING-08 | Handle ambiguous matches | `IngredientClassificationPolicy` and the UI-08 confirm/exclude flow |
| ING-09 | Classification confidence score | `IngredientConfidenceScorer` |
| UI-08 | Ingredient review screen: review classifications and make corrections | `IngredientClassificationViewModel`, `ClassifiedIngredientItemViewModel`, `IngredientClassificationPage`, `IngredientSuggestionService`; entry point `ReceiptUploadViewModel.ClassifyIngredientsCommand` |

All code is in `ProjectPantry.Core/Services` (pipeline), `ProjectPantry.Core/Models/Receipts/ReceiptClassificationContracts.cs` and `ReceiptJsonContracts.cs` (records), and `ProjectPantry.Core/ViewModels`. The only App-side file is the page.

---

## Contract decisions

- **INT-02 is the contract.** The tickets sketched `{ "rawText": [...] }` → `{ "ingredients": [...] }`. That shape has no room for quantity, confidence or "needs confirmation", so the merged INT-01/INT-02 contracts win, as CONTRIBUTING requires.
- **Both sketch shapes still exist as adapters.** `RawTextPayload` (`{"rawText":[...]}`) converts to and from `ReceiptOcrResult` and is the format of the test fixtures. `ClassificationResult` (`{"ingredients":[...]}`) summarizes entries as distinct ingredient names. Both serialize to exactly that camelCase JSON with System.Text.Json.
- **Entries are never deduplicated.** INT-02 says each line is a separate purchase, so two `KRFT SHRD CHDR` lines give two entries. Only the `{ingredients}` summary is distinct.
- **No quantity is inferred.** Quantity and unit are both set only when the receipt prints them (INT-02).
- **Rule-based only, no AI and no network.** An AI classifier can replace `RuleBasedIngredientClassifier` later with one registration line. The batch-shaped `IIngredientClassifier` allows one request per receipt. Any such implementation must read the user's key through `IApiKeyStorageService` (Windows PasswordVault), never SQLite, and should keep the rule-based classifier as its fallback.

## Pipeline

```
ReceiptOcrResult (INT-01)
  → ReceiptLineExtractor        ING-01  one candidate per printed line; price, tax flags, UPC/item number split off;
                                         "2.13 lb @ 0.59 /lb" and "2 @ 3.99" lines attached to the item above
  → NonProductLineFilter        ING-02  totals, tax, payment, card numbers, loyalty, coupons, store info, department headers;
                                         unpriced lines before the first product = header; lines after the grand total = footer
  → ProductNameNormalizer       ING-03  "KRFT SHRD CHDR" → "Shredded Cheddar"; OCR digit fixes (BROCC0LI), sizes and store brands dropped
  → ReceiptQuantityParser       ING-04  weighed amount > package size × multi-buy count > package size > multi-buy count
  → IIngredientClassifier       ING-06  RuleBasedIngredientClassifier over IngredientAliasDictionary (ING-07), scored by ING-09
  → IngredientClassificationPolicy  ING-08  status, names and IncludeInInventory
  → IReadOnlyList<ReceiptIngredientEntry> (INT-02)
```

`ReceiptIngredientParser` validates the OCR result against INT-01 and throws `ArgumentException` on a violation. A `Failed` result returns no entries. Each `EntryId` is a name-based GUID from `(ReceiptId, OCR line number)`, so parsing the same OCR result twice gives the same IDs. Logging records counts and IDs only, never receipt text.

### Status rules (ING-08)

| Classification | Status | IngredientName | SuggestedIngredientName | IncludeInInventory |
|---|---|---|---|---|
| Non-food product | `NonFood` | null | null | false |
| No match | `Unresolved` | null | cleaned product name | false |
| Ambiguous, or confidence < **0.70** | `Uncertain` | null | best guess | false |
| Confidence ≥ 0.70 | `Classified` | ingredient | ingredient | true |

The 0.70 threshold matches the OCR lane's low-confidence threshold. Ambiguous means the matched phrase is a listed ambiguous term ("pepper"), or two equally long phrases name different ingredients. The best guess is the right-most one, because receipts usually put the noun last.

### Confidence (ING-09)

| Match | Base score |
|---|---|
| Exact: the whole name is a dictionary phrase | 0.95 |
| Phrase: a dictionary phrase inside the name | 0.85 |
| Fuzzy: a misread word | 0.75 at 1 edit, minus 0.10 per extra edit, floor 0.55 |
| Ambiguous | 0.60 |
| None | 0 |

Adjustments:
- −0.05 per word that is neither matched nor a known descriptor (max −0.20).
- −0.20 for names under 3 letters.
- Multiplied by `min(1, OCR line confidence / 0.90)` only when OCR reported one; confidence is never synthesized.
- Words under 5 letters count one extra edit, because a one-letter slip often turns one real word into another ("beet" → "beef"). A misread short word therefore always goes to the user for confirmation.

### Alias dictionary (ING-07)

`IngredientAliasDictionary` holds four tables:
- **Aliases:** product phrase → pantry ingredient.
- **Ambiguous terms:** phrase → candidate ingredients.
- **Non-food phrases.**
- **Descriptor words:** words that don't change the ingredient (organic, shredded, boneless, …).

Matching is case-insensitive, with plural folding ("Tomatoes" = "tomato"). The longest phrase wins. Every table can be replaced through the constructor, like `RetailerIdentifier`'s aliases. When the same phrase appears in more than one table, aliases win over ambiguous terms, which win over non-food terms.

**Naming policy:** keep the detail a recipe needs and drop brand, form and packaging:
- "Cheddar Cheese", not "Cheese"
- "Chicken Breast", not "Chicken"
- "Milk" for whole, 2% and skim
- "Pineapple" for chunks

The team has not decided this policy yet (Team Decision #2 in `sprint2-integration-contracts.md`). Extending the dictionary is a data change: add a line to the right table and a test case.

---

## UI-08: Check your ingredients

**Getting here:** after a scan, the upload page shows the extracted text for editing and a **Classify ingredients** button. `ReceiptUploadViewModel.ClassifyIngredientsCommand` navigates here with `ReviewedOcrResult`, the user-edited lines. It is enabled only when that result passes INT-01 validation and no scan is running.

```csharp
_navigation.NavigateTo<IngredientClassificationViewModel>(ReviewedOcrResult);
```

**Reviewing.** Each product line shows:
- The receipt text.
- The pantry ingredient.
- Quantity and unit.
- A "NN% match" confidence.
- A status: Matched, Changed by you, Not sure, No match, Not food, Confirmed by you, or Excluded.

A warning bar ("N items need your confirmation") stays up while any line is undecided.

**Correcting:**

| Correction | How |
|---|---|
| Ingredient name | The field suggests known names as you type: your existing pantry ingredients first (the importer matches names exactly, so picking one reuses it rather than creating a near-duplicate), then dictionary names. |
| Ambiguous match | "Did you mean" buttons list every candidate, e.g. PEPPER → **Bell Peppers** / **Black Pepper**. |
| Quantity and unit | A number box and a unit list ("No unit" first). Both or neither, and the quantity must be positive; an invalid pair is explained on the row and blocks Continue. |
| Wrong "Not food" call | **This is food** makes the name editable (pre-filled from the receipt text). The line then needs Confirm or Exclude. |
| Uncertain or unknown line | **Confirm** accepts the shown name; **Exclude** leaves it out of the pantry. **Confirm all suggestions** confirms every pending line that has a name. |
| Matched line you don't want | Untick it. |

**Continuing.** **Continue to import** stays disabled until every line is decided and every quantity is valid. It validates each entry against INT-02, then navigates to `ReceiptImportReviewViewModel` with a `ClassifiedReceipt(ReceiptId, Entries)`.

What each kind of line becomes:
- **Confirmed, renamed, or quantity/unit changed:** `UserCorrected`, with the machine suggestion kept in `SuggestedIngredientName`.
- **Excluded, unticked or non-food:** passed on with `IncludeInInventory = false`, so it still reaches purchase history.

Parser failures and a missing parameter show friendly errors, with details in the log only. The page also has empty and busy states.

Suggestions come from `IIngredientSuggestionService`. Candidates are computed by the registered `IIngredientClassifier`, so the shared INT-02 entry didn't change, and an AI classifier would supply its own candidates. If suggestions fail (for example, the database is locked), the failure is logged and the page works without them.

## Changes to other lanes' files

- **OCR / upload lane:** a small, additive change. The OCR lane hasn't reviewed it yet and should before merge:
  - `ReceiptUploadViewModel` takes `INavigationService` and gains `ClassifyIngredientsCommand`.
  - `ReceiptUploadPage` replaces the "raw-text handoff" hint with the **Classify ingredients** button.
  - `ReceiptUploadViewModelTests` pass a navigation fake and test the handoff.

## Handoffs needed (other lanes' code, not changed here)

1. **UI-04 (shared styles):** `PantryNumberBoxStyle` in `Styles/Controls.xaml` is `BasedOn="{StaticResource DefaultNumberBoxStyle}"`. That key doesn't exist in this WinUI version, so any NumberBox using the style crashes its page during navigation (STATUS_STOWED_EXCEPTION, logged as "Cannot find a Resource with the Name/Key DefaultNumberBoxStyle"). Nothing else uses the style; the review page uses the default NumberBox style until it's fixed.
2. **Import review lane (`ReceiptImportReviewViewModel`):** implement `INavigationAware` and accept `ClassifiedReceipt`:
   - Replace `LoadFakeIngredients()`, and use `ClassifiedReceipt.ReceiptId` instead of a new GUID.
   - In `ReceiptImportReviewItem.ToContract()`, keep the incoming `Status`, `SuggestedIngredientName`, `ClassificationConfidence` and `OcrLineSequenceNumber`. Don't recompute them.
   - Allow a null quantity/unit; INT-02 makes those lines history-only.
   - Don't offer `IncludeInInventory` for `NonFood`/`Uncertain`/`Unresolved` entries.
3. **DI owner:** this work added only these lines:
   - `App.xaml.cs`: `IIngredientClassifier` → `RuleBasedIngredientClassifier`, `IReceiptIngredientParser` → `ReceiptIngredientParser`, `IIngredientSuggestionService` → `IngredientSuggestionService` (singletons), and `IngredientClassificationViewModel` (transient).
   - `ViewRegistry.cs`: one `Register` line.

   `RuleBasedIngredientClassifier`'s and `IngredientSuggestionService`'s optional `IngredientAliasDictionary` parameter falls back to the defaults when no dictionary is registered. `ReceiptUploadViewModel`'s new `INavigationService` parameter uses the existing registration.

## Tests

| File | Covers |
|---|---|
| `Models/ReceiptJsonContractTests` | Exact camelCase JSON, round trips, required properties, OCR conversion, the `{ingredients}` summary, every fixture loads |
| `Services/ReceiptLineExtractorTests` | Price/flag/item-code splitting (Walmart, Target, Costco formats), negative prices, detail lines, separators, sequence/confidence, text fallback |
| `Services/NonProductLineFilterTests` | Every non-product category, products that must survive (TOTAL CEREAL, CASHEWS, KOOL AID, MEMBER'S MARK), header/footer position rules, exact products per fixture |
| `Services/ProductNameNormalizerTests` | Abbreviations, brands, sizes, OCR digit fixes |
| `Services/ReceiptQuantityParserTests` | Every unit, weighed items, multi-buy, count × size, no inferred quantity |
| `Services/IngredientAliasDictionaryTests` | Plural folding, longest phrase, non-food, ambiguous, overrides, validation |
| `Services/IngredientConfidenceScorerTests` | Each base, penalty, OCR scaling, clamping, rounding |
| `Services/RuleBasedIngredientClassifierTests` | Exact/phrase/fuzzy/ambiguous/none, non-food, OCR confidence, batch order, cancellation |
| `Services/IngredientClassificationPolicyTests` | Status table, threshold boundary, INT-02 validity of every outcome |
| `Services/ReceiptIngredientParserTests` | **Fixture-driven end to end:** every line of five receipts; INT-02 and import-request validity; duplicates kept; stable IDs; OCR-uncertain lines; failure and contract-violation paths; swapping the classifier and the OCR processor |
| `Services/IngredientSuggestionServiceTests` | Pantry names first, de-duplication, repository failure fallback, cancellation, candidates only for ambiguous lines |
| `ViewModels/ClassifiedIngredientItemViewModelTests` | Unit options, quantity/unit pairing errors, quantity corrections, "This is food" then confirm/exclude, name suggestions (order, limit, exact match left out), candidate picks |
| `ViewModels/IngredientClassificationViewModelTests` | Loading, confirm/exclude gating, quantity errors blocking Continue, Continue handoff contents, renames, food override, suggestions loaded once and failure-tolerant, errors, empty, busy, cancellation, the real parser and suggestion service end to end |
| `ViewModels/ReceiptUploadViewModelTests` (added cases) | Classify ingredients: disabled before a scan, after a failed scan, with no lines left, while scanning and after choosing another file; navigates with the edited lines |

Runtime check: the page was also driven through Windows UI Automation in the running app, with a temporary start-on-UI-08 shell change that was not committed. Rows rendered with every correction control, a candidate pick and "This is food" worked, and Continue stayed blocked until the rows were decided, then opened import review.

The fixtures are in `tests/ProjectPantry.Tests/Fixtures/Receipts/*.json`, in the `{ "rawText": [...] }` shape: `walmart_grocery`, `kroger_produce`, `costco_bulk`, `target_mixed` and `noisy_aldi`. Their expected results live in the tests, not in the fixture files. `FixtureReceiptOcrProcessor` is an `IReceiptOcrProcessor` that returns a fixture, for pipeline tests without Tesseract. It is test-only; the app keeps the real OCR registration.

Run:

```powershell
dotnet test tests\ProjectPantry.Tests
docker build -t pantry-tests .
```

## Known limitations

- **The dictionary covers common groceries only (183 food phrases).** Anything else becomes Unresolved, which is the safe outcome. Coverage grows by adding data.
- **No receipt has perfect rules.** The fixtures cover Walmart, Kroger, Costco, Target and ALDI layouts. Other layouts may need new filter keywords. Every removed line is reported with its reason (`ReceiptLineFilterResult.Removed`), which makes diagnosis easier.
- **Without any prices, the header rule is off.** Hand-typed text without prices keeps the store name as a line, which shows as Unresolved and can be excluded.
- **Fuzzy matching compares single words only.** Misread multi-word phrases fall back to a single-word match or no match.
- **The user's own pantry names are only offered as suggestions.** The classifier itself doesn't match against existing `IngredientEntity` names yet; doing so would be a good next step.
- **Back loses the OCR edits.** UI-08's Back returns to a new upload page (view models are transient), so the scan and edits must be redone. Keeping that state belongs to the navigation and presentation owners.
- **The upload → classify step needs a manual check.** The file picker and drag-and-drop can't be driven by UI Automation here, so this hop is covered by unit tests. To check by hand: scan a receipt, edit a line, press **Classify ingredients**, and confirm the page lists that edited line.

---

## Receipt ingestion pipeline (LLM-ready)

A second, self-contained path from raw OCR text to pantry items, built for an AI classifier and for learning from the user's corrections. It sits beside the UI-08 flow above and changes none of it. There is no DI registration and no App code yet.

```
string ocrText
  → ReceiptLineFilter                 extractor + non-product filter, price, quantity as printed, NormalizedKey
  → IAliasRepository.LookupAsync      one query; confirmed lines resolve here (Source = Alias, confidence 1)
  → IReceiptLineClassifier            ONE call per receipt, only distinct unresolved lines + existing pantry names;
                                      skipped entirely when every line has an alias
  → ReceiptClassificationValidator    pair results to lines by echoed text; drop isFood=false; reject malformed
  → IngredientNameMatcher             reuse an existing ingredient's spelling (case, plurals, small typos)
  → IReadOnlyList<ParsedReceiptItem>  receipt order, duplicates kept; Source = Alias | Classifier | Unresolved
IReceiptIngestor.ConfirmItemsAsync → IAliasRepository.UpsertAsync
```

Entry point: `IReceiptIngestor` / `ReceiptIngestor` (`IngestAsync(ocrText, store)`, `ConfirmItemsAsync(items, store)`).

- **Quantities are as printed.** "1.32 lb @ 2.99/lb" gives 1.32 Pound and "2 @ 3.49" gives 2 Count.
  - Unlike `ReceiptQuantityParser`, nothing is multiplied or converted. "1 DZ" gives no quantity.
  - A printed quantity beats the classifier's. The classifier's amount is used only when nothing was printed.
- **NormalizedKey** is the alias identity:
  - upper-case, with prices, UPC/PLU codes, printed quantities and Walmart's F/KF flags removed
  - common OCR swaps fixed (BROCC0LI, MlLK), whitespace collapsed
  - package sizes ("32OZ") kept

  As a result, `bnls chkn brst` at ALDI and `BNLS CHKN BRST` at Walmart share a key.
- **Rejected or missing classifier results are kept as `Unresolved`** (no name, confidence 0) so the review UI can show them. Only non-food lines are dropped.
  - Rejection reasons: confidence outside 0..1, blank or over-100-char name, amount ≤ 0, amount without a unit or a unit without an amount, unknown unit, duplicate result.
  - A classifier exception, other than cancellation, leaves every line it was given `Unresolved`.
- **Name matching** checks, in order:
  1. exact match ignoring case
  2. same words after `IngredientAliasDictionary.Tokenize` (plurals, punctuation), or same letters ignoring spaces
  3. the same word count with misspellings: 1 edit in words of 6+ letters, 2 edits in words of 8+

  Shorter words must match exactly ("Beef" ≠ "Beet"), and a tie between two ingredients is no match. The importer still matches names exactly (INT-04), so this is what prevents near-duplicates.

### Alias table (`IngredientAliases`, migration `AddIngredientAliases`)

| Column | Notes |
|---|---|
| `NormalizedKey` | max 200 |
| `IngredientName` | max 100, NOCASE. A name rather than a foreign key, because the user may confirm an ingredient the importer hasn't created yet (Team Decision #3) |
| `Store` | nullable, max 100, NOCASE |
| `CreatedAt`, `ConfirmedAt` | UTC |

- Two filtered unique indexes allow one row per `(key, store)` plus one store-less row per key, since SQLite treats NULLs as distinct.
- Lookup prefers the receipt's store, then the most recently confirmed row for that key from any store.
- Upsert keeps `CreatedAt` and moves `ConfirmedAt` forward.

### The real LLM classifier (not built)

Only the test fake implements `IReceiptLineClassifier`. The `TODO(LLM)` block in `IReceiptLineClassifier.cs` lists the requirements:
- one structured-output request per receipt, echoing `raw`
- the API key read through `IApiKeyStorageService` at call time, never stored in SQLite and never logged
- counts-only logging
- a timeout and cancellation
- an empty result on failure

Registering it, with `IReceiptIngestor` and `IAliasRepository`, belongs to the DI owner.

### Tests

| File | Covers |
|---|---|
| `Fixtures/Receipts/Text/*.txt` | Six raw receipts: `aldi_weekly`, `kroger_meat_produce`, `kroger_multi_buy`, `walmart_supercenter`, `walmart_neighborhood`, `aldi_noisy_ocr` |
| `Services/ReceiptLineFilterTests` | Exact lines per fixture; each non-item category; weighed, multi-buy and inline quantities; no conversion; key normalization and stability |
| `Data/AliasRepositoryTests` | Insert and update timestamps, store preference and fallback, store-less uniqueness (including the raw schema), validation |
| `Services/ReceiptClassificationValidatorTests` | Each rejection reason, pairing by text, duplicates, unit names |
| `Services/IngredientNameMatcherTests` | Case, plurals, punctuation, spacing, typos, short-word guard, ties |
| `Services/ReceiptIngestorTests` | End to end over in-memory SQLite with `FakeReceiptLineClassifier`: one classifier call per receipt, non-food dropped, unresolved kept, **confirmed lines resolve by alias on the next ingest without calling the classifier**, classifier failure, malformed output, cancellation |

`Data/InMemoryTestDatabase` keeps one open `:memory:` connection and runs the real migrations.
