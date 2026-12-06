# Recipe Details and Cooking History (REC-01 to REC-07, NUT-01)

Sprint 4's recipe-details lane: what the recipe pages now show and save, and the two tasks deferred as future work, with the reasons and a starting point for each. The recipe types themselves are described in [`../sprint3/recipe-generation-contract.md`](../sprint3/recipe-generation-contract.md).

## Status

| ID | Status | Where |
| --- | --- | --- |
| REC-01 Recipe details | Built | `RecipeDetailPage` shows ingredients with amounts and units (split into "From your pantry" and "You'd need to buy"), servings, meal type and numbered steps. `RecipeContractValidation` rejects a recipe with no ingredients or no steps before it reaches the page. Amounts are rounded to two places before the unit is pluralised, so 0.999 cups reads "1 cup". |
| REC-02 Prep and cook time | Built | The detail line gives the total and whichever of prep and cook the recipe has: "20 min (cook 20 min)". The parser stores a missing time as 0, so a 0 part is left out rather than shown as "0 min". |
| REC-03 Serving adjustment | Open | No servings control on the detail page here. Servings can only be asked for before generating, and the AI writes the amounts. The cooking workflow (`cooking-workflow-v2`, PR #40) adds "Adjust Servings", which rescales amounts by target servings ÷ recipe servings, rounded to three places. It has no tests for the rescaling yet. |
| REC-04 Saved recipes after reopening | Built | Saved recipes are rows in the SQLite `SavedRecipes` table, holding the whole `RecipeDto` as JSON. Saving a recipe identical to one already saved returns the existing save. A row that can't be read is left out of the list instead of failing the whole page. |
| REC-05, REC-06 Cooking history | Future work | See [Cooking history](#future-work-cooking-history-rec-05-rec-06). |
| REC-07 Recipe workflow tests | Built | Generation: `RecipeGenerationServiceTests`, `RecipeResponseParserTests`, `RecipeGenerationViewModelTests`. Details: `RecipeItemViewModelTests`, `RecipeDetailViewModelTests`. Saving and reopening: `SavedRecipeRepositoryTests` (including a save surviving a database reopen), `SavedRecipesViewModelTests`. |
| NUT-01 Nutrition estimates | Future work | See [Nutrition estimates](#future-work-nutrition-estimates-nut-01). |

## Future work: cooking history (REC-05, REC-06)

Deferred because recording it needs schema work, which the sprint plan says to document instead.

### What exists

Nothing on `master` records that a recipe was cooked. PR #40 adds a `CookedMealLedger` table with one row per finished cooking session: `SessionId`, `RecipeId`, `Fingerprint`, `AppliedAtUtc` and `DeductionsJson`. It's written when the user confirms **Finish cooking**, in the same transaction as the pantry deductions. Its own doc comment says it isn't a cooking history: it exists so that applying the same session twice does nothing.

### Why the ledger isn't enough

- **No title.** A row holds only a `RecipeId`, and that ID doesn't point to any table, so a history list would have nothing to show.
- **The recipe ID isn't stable.** It comes from `RecipeItemViewModel.Id`, a new `Guid` each time a view model is made. Opening the same saved recipe twice gives two IDs, and neither is the recipe's `SavedRecipe.Id`, so history couldn't group by recipe or open it again.
- **Unsaved recipes have no identity.** Generated recipes have no ID (Team Decision 1 in the recipe contract), and the results live only in memory until the app closes, so a history entry for one would have nothing to open.
- **Only cooking mode writes a row.** There's no way to mark a recipe as cooked without going through cooking mode.

### Suggested starting point

This builds on the cooking workflow, so PR #40 needs to merge first.

1. **Stable recipe ID.** When the recipe was opened from Saved Recipes, pass its `SavedRecipe.Id` as the cooking session's `RecipeId`. For an unsaved recipe, either save it when cooking finishes or record the entry with no link. That choice is for the team.
2. **One new table**, for example `CookedRecipes`: `SessionId` (key), `SavedRecipeId` (nullable), `Title`, `Servings`, `CookedAtUtc`. Keeping the title and servings on the row means an entry still reads when the recipe was never saved, without copying the whole recipe (recipe versioning is deferred). `SavedRecipes` is unchanged. Adding these columns to `CookedMealLedger` would also work, but it would mix the idempotency record with history the user sees.
3. **Write it with the ledger row**, inside `CookingConsumptionService.ApplyAsync`'s transaction. A rolled-back finish then leaves no history, and a repeated session adds none.
4. **REC-06 list.** A repository method returning entries newest first, and a simple list of title, date and servings. An entry with a `SavedRecipeId` opens that recipe.
5. **Tests.** Data tests for a row being written, rolled back and not duplicated on retry; ViewModel tests for the list and its empty state.

## Future work: nutrition estimates (NUT-01)

Not shown, because no reliable source or existing data is available, and the sprint plan says not to invent values.

### What was checked

- `RecipeDto` has no nutrition fields, and the prompt and JSON schema don't ask for any.
- Pantry ingredients (`IngredientEntity`) store only a name, category and default unit.
- Receipts carry no nutrition figures. The AI receipt reader keeps descriptors such as "2%" or "low sodium" in names, and that's all.

Asking the AI for figures wasn't taken up: they would be the model's guess, not a reliable source, even when labelled as estimates.

### What it would take

- **A nutrition source**, such as USDA FoodData Central, matched to ingredient names. Building a nutrition database is deferred.
- **Converting recipe amounts into the source's weights**, so that "1 cup flour" becomes grams. That needs ingredient-density conversions, which are also deferred, and no unit conversion exists today (Team Decision 3 in the recipe contract).

So NUT-01 depends on two items the sprint plan defers.

### Rules for whoever picks it up

- Label every figure as an estimate and name its source.
- When an ingredient has no data, say so. Never show 0 or a total that silently leaves it out.
