# Alias Learning: Integrating the Recovered Pipeline

`feature/alias-learning/cwils197` started as one recovered WIP commit (`59fee94`, on `14773ad`). It held a second route from OCR text to pantry items, written beside the live receipt pipeline and never called by the app. It also held the feature the live pipeline lacked: learning from the user's corrections.

The result is one pipeline with `ReceiptIngredientParser` as its entry point. This document records what happened to each recovered piece and why. How the finished pipeline behaves is described in [Learned aliases](../sprint2-ingredient-classification.md#learned-aliases).

**Keep** means the file stays. **Merge** means its useful part moved into live code and the file is gone. **Drop** means it is gone because live code already does the job.

## Production code

| Recovered piece | Decision | Why |
|---|---|---|
| `IngredientAliasEntity`, the `PantryDbContext` configuration | Keep | This is the learning feature. The live pipeline has nothing like it. Only the doc comment changed, because the key's definition moved. |
| `IAliasRepository`, `AliasRepository` | Keep, extended | Lookup (store first, then most recent) and upsert are what the feature needs. Added `StageUpsertAsync`, because the importer holds SQLite's write lock in its transaction and a second connection would block. It follows the pattern of `IPurchaseHistoryRepository.StageImportAsync`, which has since been removed because nothing called it. An over-long store name is now cut instead of throwing, so it can't fail an import. |
| Migration `20261026135903_AddIngredientAliases` | Regenerated | Replaced by `20261109071302_AddIngredientAliases` using `dotnet ef`. The table and indexes are the same; only the name and timestamp differ. |
| `IngredientNameMatcher`, `EditDistance` | Keep, extended | Nothing live did this. `RuleBasedIngredientClassifier` also uses `EditDistance`. Added `MatchSameName`, because the misspelling step joins different ingredients (Mustard and Custard) and is only safe where a person checks the result. |
| `ReceiptLineFilter` | Merge, then drop | It duplicated `ReceiptLineExtractor`, `NonProductLineFilter` and `ReceiptQuantityParser`. What the live code lacked moved there: the total printed on a detail line, the KF flag and flags after an item code, an item with a detail line never being store header, and an inline multi-buy or QTY count. `NormalizedKey` moved to `ProductNameNormalizer.AliasKey`. |
| `ReceiptLineExtractor.Extract(string)` overload | Drop | Only `ReceiptLineFilter` called it. The live entry point takes `ReceiptOcrResult`. |
| `ReceiptIngestor`, `IReceiptIngestor` | Merge, then drop | Its order (aliases, then classify the rest, then match names) is now inside `ReceiptIngredientParser`, and `ConfirmItemsAsync` became the importer's alias step. Its output type, `ParsedReceiptItem`, duplicated INT-02's `ReceiptIngredientEntry`. |
| `IReceiptLineClassifier` | Drop | Only a test fake implemented it. `IIngredientClassifier` already has the batch shape for a remote classifier, and two classifier interfaces would be one too many. The `TODO(LLM)` requirements it listed are the ones the AI work must meet anyway. |
| `ReceiptClassificationValidator` | Drop | It validates the replies of a classifier that doesn't exist. Live classifications go through `IngredientClassificationPolicy` and INT-02 validation. |
| `ReceiptIngestionContracts` | Merge, then drop | `ConfirmedReceiptItem` moved to `ReceiptClassificationContracts`. Everything else described the dropped types. |
| The `RuleBasedIngredientClassifier` change | Keep | It only moved the edit-distance code into `Helpers/EditDistance`. |

Two recovered behaviours were deliberately not carried over, because the live behaviour is documented and tested:

- **Quantities.** The recovered filter returned what was printed, so `DEL MONTE CORN 15OZ` with `2 @ 1.48` was 2 Count and `1 DZ` gave no quantity. The live parser multiplies a count by the package size (30 Ounce) and reads a dozen as 12 Count (ING-04). The recovered tests that disagreed went with the recovered filter.
- **A classifier failure.** The recovered ingestor left every line Unresolved. The live parser lets the exception reach the review page, which shows an error and logs it. An alias or pantry lookup failure does fall back quietly, because those steps are optional.

## Tests and fixtures

| Recovered piece | Decision | Why |
|---|---|---|
| `Fixtures/Receipts/Text/*.txt`, `ReceiptTextFixtures` | Keep | They found the faults listed above. `ReceiptTextFixtureTests` runs all six through the live pipeline, line by line. |
| `Data/AliasRepositoryTests` | Keep, moved to `TestDatabase` | Same tests over the shared helper, which is a real migrated file database. Added staging and store-length cases. |
| `Data/InMemoryTestDatabase` | Drop | `TestDatabase` already does this. Its small settable clock moved into `AliasRepositoryTests`. |
| `Services/IngredientNameMatcherTests` | Keep, extended | Added same-name matching and why it stays apart from misspellings. |
| `Services/ReceiptLineFilterTests` | Merge, then drop | The 24 non-item lines moved to `NonProductLineFilterTests`. The per-fixture table, order and raw-text checks moved to `ReceiptTextFixtureTests`. Key cases moved to `ProductNameNormalizerTests`. Quantity cases that contradict ING-04 went with the filter. |
| `Services/ReceiptIngestorTests` | Merge, then drop | Live versions cover it: `ReceiptIngredientParserTests` (aliases first, classifier skipped or given only unlearned lines, failures), `ReceiptInventoryImporterTests` (what is learned), `AliasLearningEndToEndTests` (the whole loop). |
| `Services/ReceiptClassificationValidatorTests`, `Fixtures/FakeReceiptLineClassifier` | Drop | They went with the code they tested. |

## What the fixtures found in the live pipeline

| Receipt | Before | Now |
|---|---|---|
| `kroger_multi_buy` | `KRO LARGE EGGS 12CT` and `YOPLAIT ORIG STRWBRY 6OZ` were discarded as store header, because their price is on the line below | Kept, with the price from that line |
| `walmart_supercenter`, `walmart_neighborhood` | Names became "Bananas Kf" and "Red Onions Kf", and `GV SHRD MOZZ F` kept its flag when OCR moved the price, costing 0.05 to 0.15 confidence | The flags are removed |
| Recovered test cases | `BNLS CHKN BRST 2 @ 3.49 6.98` and `COKE ZERO QTY 3` gave no quantity | 2 Count and 3 Count |

One fixture result was kept as it is: `MlLK 2% GAL` stays Uncertain, because a tested Sprint 2 decision asks the user to confirm a misread word. Its alias key does read `MILK 2% GAL`, so once the user has named either spelling, both resolve.

## Contract changes

Recorded in `docs/sprint2-integration-contracts.md`:

- **INT-02:** `ParseAsync` takes an optional store, and `ReceiptIngredientEntry` gains `MatchKind`. INT-02 and INT-03 were independent parallel consumers; retailer identification now runs first so its name can choose between aliases. A retailer failure still doesn't stop parsing.
- **INT-04:** ingredient names match on the same name (case, plurals, punctuation, spacing) rather than exact text. Misspellings still aren't merged at import. Learned aliases commit in the import's transaction.

## Known gaps

- There is no screen for viewing or deleting aliases. Correcting the line again replaces the alias for that store.
- Excluding a line isn't learned, so an excluded line is asked about again.
- A misspelling typed at review creates a new ingredient, as it did before.
- A line whose misread isn't covered by `AliasKey` needs correcting once per spelling.
