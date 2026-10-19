# Ingredient Classification: ING-01 to ING-09 and UI-08

**Status:** implemented and tested in Core. The UI-08 page is built and registered, but **it can't be reached from the app** until the OCR lane adds its handoff (see "Handoffs needed").

This work implements the INT-02 contract (`IReceiptIngredientParser`). It turns an INT-01 `ReceiptOcrResult` into one `ReceiptIngredientEntry` per purchased line. It also adds the review page where the user confirms uncertain matches before import.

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
| UI-08 | Classification review UI | `IngredientClassificationViewModel`, `ClassifiedIngredientItemViewModel`, `IngredientClassificationPage` |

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

Navigate here with the reviewed `ReceiptOcrResult` as the parameter:

```csharp
_navigation.NavigateTo<IngredientClassificationViewModel>(ReviewedOcrResult);
```

The page:
- Classifies the receipt and lists every product line with its receipt text, an editable pantry ingredient, the quantity, a "NN% match" confidence and a status.
- Shows a warning bar ("N items need your confirmation") while any Uncertain or Unresolved line is undecided. Each such line has **Confirm**, which accepts the shown name (edit it first to correct it), and **Exclude**. **Confirm all suggestions** confirms every pending line that has a name.
- Keeps **Continue to import** disabled until every uncertain line is decided. Continue validates every entry against INT-02, then navigates to `ReceiptImportReviewViewModel` with a `ClassifiedReceipt(ReceiptId, Entries)`.
- Turns a confirmed or renamed line into `UserCorrected`, with the machine suggestion kept in `SuggestedIngredientName`. Excluded and non-food lines are passed on with `IncludeInInventory = false`, so they still reach purchase history.
- Shows friendly errors for parser failures and a missing parameter, with details in the log only. Also handles an empty state and a busy state.

## Handoffs needed (other lanes' code, not changed here)

1. **OCR / upload lane (`ReceiptUploadViewModel`, `ReceiptUploadPage`):** add a "Classify ingredients" button whose command calls the `NavigateTo` line above with `ReviewedOcrResult`. Until then UI-08 can't be reached.
2. **Import review lane (`ReceiptImportReviewViewModel`):** implement `INavigationAware` and accept `ClassifiedReceipt`:
   - Replace `LoadFakeIngredients()`, and use `ClassifiedReceipt.ReceiptId` instead of a new GUID.
   - In `ReceiptImportReviewItem.ToContract()`, keep the incoming `Status`, `SuggestedIngredientName`, `ClassificationConfidence` and `OcrLineSequenceNumber`. Don't recompute them.
   - Allow a null quantity/unit; INT-02 makes those lines history-only.
   - Don't offer `IncludeInInventory` for `NonFood`/`Uncertain`/`Unresolved` entries.
3. **DI owner:** this work added only these lines:
   - `App.xaml.cs`: `IIngredientClassifier` → `RuleBasedIngredientClassifier`, `IReceiptIngredientParser` → `ReceiptIngredientParser` (singletons), and `IngredientClassificationViewModel` (transient).
   - `ViewRegistry.cs`: one `Register` line.

   `RuleBasedIngredientClassifier`'s optional `IngredientAliasDictionary` parameter falls back to the defaults when no dictionary is registered.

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
| `ViewModels/IngredientClassificationViewModelTests` | Loading, confirm/exclude gating, Continue handoff contents, renames, errors, empty, busy, cancellation, the real parser end to end |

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
- **The user's own pantry names aren't used for matching yet.** Matching against existing `IngredientEntity` names would be a good next step.
