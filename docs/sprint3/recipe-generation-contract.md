# Sprint 3 Recipe Generation Contract (AI-01, AI-04)

This contract defines the boundary between the AI step (prompt, generation, and parsing) and the recipe pages that use its output. The types live in `ProjectPantry.Core.Models.Recipes` and `ProjectPantry.Core.Services`. None of them depend on WinUI, a particular AI provider, or EF entities, so a page can be built and tested against a fake `IRecipeGenerationService` that returns these DTOs directly.

## System Boundaries

| Step | Produces | Consumes |
| --- | --- | --- |
| Pantry snapshot (AI-05) | `IReadOnlyList<PantrySnapshotItem>` | Inventory rows through `IInventoryRepository` |
| Recipe options UI | `RecipeGenerationOptions` | User input |
| Recipe generation (AI-01: prompt, provider, parser) | `RecipeGenerationResult` | `RecipeGenerationRequest`, plus the provider and API key saved in Settings |
| Recipe pages (teammate) | Display, saving, cooking mode | `RecipeDto` list from a successful result, or `Failure` + `Message` |

Dependency flow: inventory → snapshot → request → `IRecipeGenerationService.GenerateAsync` → result → recipe pages. The service loads the provider and key itself, so callers never handle the API key. Nothing in these types points back to the UI or persistence.

## Request Types

**Producer / owner:** the caller (a ViewModel) builds the request from the AI-05 snapshot builder and the user's options.

### `PantrySnapshotItem`

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `Name` | Yes | Pantry ingredient name (`IngredientEntity.Name`), e.g. `Spinach`. |
| `Quantity` | Yes | Amount on hand, as the user entered it, in `Unit`. Always > 0: rows with zero or negative quantity are left out of the snapshot. |
| `Unit` | Yes | `MeasurementUnit` the quantity was entered in. No conversion is applied. |
| `ExpirationDate` | No | Soonest expiry among the combined rows. The prompt asks the AI to prefer items that expire soon. |
| `StorageLocation` | No | Pantry / Fridge / Freezer / Other, for context only. |

Inventory rows with the same name and unit are combined into one item (quantities summed). Rows with the same name but different units stay separate, because no unit conversion exists yet.

### `RecipeGenerationOptions`

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `Servings` | No | Target servings. Positive when provided; null lets the AI choose. |
| `MaxTotalTimeMinutes` | No | Upper bound on prep + cook time. Positive when provided; null means no limit. |
| `MealType` | Yes (default `Any`) | `Any`, `Breakfast`, `Lunch`, `Dinner`, `Snack`, or `Dessert`. |
| `RecipeCount` | Yes (default 3) | How many recipes to ask for, from 1 to 10. The AI may return fewer, and the service then returns whatever is valid; extras beyond the count are dropped. |

### `RecipeGenerationRequest`

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `Pantry` | Yes | The snapshot. An empty list (or one with nothing usable) returns `NoUsablePantryData` without calling the AI. |
| `Options` | Yes | As above. Out-of-range values are repaired, not rejected: non-positive `Servings` / `MaxTotalTimeMinutes` mean no preference, and `RecipeCount` is clamped to 1..10. |

## Output Types (AI-04)

**Producer / owner:** recipe generation, through `IRecipeGenerationService`.
**Consumers:** recipe pages, and later recipe saving and inventory consumption.

### `RecipeDto`

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `Title` | Yes | Non-blank recipe name. |
| `Description` | Yes | One or two sentences. May be empty, never null. |
| `Servings` | Yes | Positive. Matches the requested servings when one was given. |
| `PrepTimeMinutes` | Yes | ≥ 0. |
| `CookTimeMinutes` | Yes | ≥ 0. |
| `TotalTimeMinutes` | Computed | `PrepTimeMinutes + CookTimeMinutes`. Not serialized. |
| `MealType` | Yes | One of the `MealType` values. An unrecognised value from the AI becomes `Any`. |
| `Ingredients` | Yes | At least one `RecipeIngredientDto`, in the order to display them. |
| `Instructions` | Yes | At least one non-blank step, in cooking order. Steps carry no numbering ("1.") because the page numbers them. |

There is no recipe ID. Generated recipes are transient until a teammate's save flow assigns one (see Team Decisions).

### `RecipeIngredientDto`

| Field | Required? | Meaning / validation |
| --- | --- | --- |
| `Name` | Yes | Max 100 characters (`IngredientEntity.Name`). When `IsFromPantry` is true, this is the pantry snapshot name exactly, so it matches an inventory row by the same trimmed, case-insensitive rule INT-04 uses. |
| `Amount` | No | Positive decimal in `Unit`. Null for "to taste" items. |
| `Unit` | No | See the unit rule below. |
| `IsFromPantry` | Yes | True when the recipe uses an item from the snapshot. False for an optional addition the user would need to buy. |
| `Notes` | No | Preparation detail, e.g. "finely diced" or "optional". |

**Unit rule:** pantry quantities are stored as an amount plus the `MeasurementUnit` they were entered in (`Gram`, `Cup`, `Count`, …), stored by name. A recipe ingredient's `Unit` uses the same names (`"Gram"`, not `"g"`) whenever one fits, so availability checks and later inventory consumption can compare `Amount`/`Unit` with pantry rows directly (`Enum.TryParse<MeasurementUnit>(unit, ignoreCase: true, ...)`). The parser maps common abbreviations (`g`, `tbsp`, `oz`, …) to these names. A unit with no `MeasurementUnit` equivalent (`"pinch"`, `"clove"`) is kept as free text and should be treated as "can't compare". Countable items use `"Count"` (or null). For pantry items the prompt asks the AI to use the snapshot's unit and not to exceed the quantity on hand, but consumers should still check rather than trust it.

**Parser repairs:** if an ingredient name matches a pantry item case-insensitively, the pantry's spelling is used; if the AI omits `isFromPantry`, it is set from that match. A recipe with no servings gets the requested servings (and is dropped if none were requested). Negative times become 0, an unknown meal type becomes `Any`, a non-positive amount becomes null, and step numbers ("1.", "Step 2:") are stripped from instructions.

### `RecipeGenerationResult`

| Field | Meaning |
| --- | --- |
| `Success` | `Failure is null`. |
| `Recipes` | On success, at least one recipe that passes `RecipeContractValidation.ValidateRecipe`. On failure, always empty. |
| `Failure` | Null on success, otherwise a `RecipeGenerationFailure`. |
| `Message` | On failure, a message safe to show the user (it never contains the key or the raw provider body). |

### `RecipeGenerationFailure`

| Value | When | What the user should do |
| --- | --- | --- |
| `MissingApiKey` | No provider is selected, the provider isn't supported, or no key is saved for it. | Open Settings and add a key. |
| `InvalidApiKey` | The key fails the Settings format check, or the provider returns 401/403 (Gemini: 400 for an invalid key). | Fix the key in Settings. |
| `RateLimited` | The provider returns 429. | Wait and try again. |
| `Network` | No connection, a timeout (90 s), a provider 5xx, or any other unexpected HTTP status (e.g. 400/404 when a model is retired). | Check the connection and try again. |
| `EmptyResponse` | The provider answered but returned no text, or declined the request (Anthropic `stop_reason: "refusal"`, OpenAI `refusal`, Gemini safety block); the message says it was declined. | Try again, or change the options. |
| `MalformedResponse` | The reply contained no valid recipe, even after one automatic retry (two requests in total). | Try again, or change the options. |
| `NoUsablePantryData` | The snapshot is empty. No request is sent. | Add pantry items first. |

Only `MalformedResponse` is retried; every other failure is returned straight away. Partial results are still successes: if the AI returns three recipes and one is missing its instructions, that one is dropped and the other two come back. Cancellation is not a failure value: cancelling the token throws `OperationCanceledException`, the same as in sprint 2.

## `IRecipeGenerationService`

```csharp
Task<RecipeGenerationResult> GenerateAsync(RecipeGenerationRequest request, CancellationToken cancellationToken = default);
```

The service reads the selected provider (`UserSettings` key `AiProvider`: `Anthropic`, `OpenAI`, or `Google Gemini`) and its key (`IApiKeyStorageService`, backed by Windows Credential Locker) before every request. The key is never in a DTO, a log, or the database. All provider HTTP traffic stays in Core services; ViewModels only call `GenerateAsync` and bind to a loading flag.

## Implementation (Phase 2)

All of this lives in `ProjectPantry.Core.Services` and is registered in `App.xaml.cs`.

| Piece | Type | Notes |
| --- | --- | --- |
| Config (AI-02) | `IAiProviderConfigLoader` / `AiProviderConfigLoader` | Reads `AiProvider` (default `Anthropic`) and the Credential Locker key; runs `ApiKeyFormatValidator` (shared with the Settings page). |
| Snapshot (AI-05) | `IPantrySnapshotBuilder` / `PantrySnapshotBuilder` | `IInventoryRepository.GetAllAsync`, skip non-positive quantities, combine same name + unit, soonest expiry first. |
| Prompt (AI-06/10) | `IRecipePromptBuilder` / `RecipePromptBuilder` | "AVAILABLE IN PANTRY" (with "use soon" within 3 days and "expired" flags) and "OPTIONAL ADDITIONS" sections, the options, and the JSON Schema. |
| Providers (AI-03/07) | `IRecipeModelClient`: `AnthropicRecipeClient`, `OpenAiRecipeClient`, `GeminiRecipeClient` | Each uses its provider's structured/JSON mode with the same schema. 90 s `HttpClient` timeout; the key goes only in a header. |
| Parser (AI-08) | `IRecipeResponseParser` / `RecipeResponseParser` | Strips code fences and surrounding prose, reads each recipe and ingredient on its own, repairs or drops bad items. |
| Orchestration (AI-01) | `RecipeGenerationService` | Config → pantry check → prompt → provider → parser, with one retry on a malformed reply. |
| Loading state (AI-09) | `RecipeGenerationViewModel` | `GenerateCommand` / `GenerateCancelCommand`, `IsGenerating` (also drives `IsBusy`), `Recipes`, `ErrorMessage`, `HasError`, `LastFailure`, and the option properties. |

Models and output modes:

| Provider | Model | Output mode |
| --- | --- | --- |
| Anthropic | `claude-opus-5-5`, effort `low` | `output_config.format` json_schema, `fallbacks: "default"` (beta `server-side-fallback-2026-07-01`), API version `2026-10-21` |
| OpenAI | `gpt-5-mini`, reasoning effort `low` | Chat Completions `response_format` json_schema, `strict: true` |
| Google Gemini | `gemini-2.5-flash` | `generationConfig.responseMimeType` `application/json` + `responseJsonSchema` |

The model IDs are constants on each client (`AnthropicRecipeClient.Model` and so on).

## Example Recipe JSON

This is the shape the AI is asked to return (`{ "recipes": [ ... ] }`), and also what `System.Text.Json` with `JsonSerializerOptions.Web` produces for a `RecipeDto`:

```json
{
  "recipes": [
    {
      "title": "Spinach and Feta Omelette",
      "description": "A quick breakfast that uses up the spinach before it wilts.",
      "servings": 2,
      "prepTimeMinutes": 5,
      "cookTimeMinutes": 10,
      "mealType": "Breakfast",
      "ingredients": [
        { "name": "Eggs", "amount": 4, "unit": "Count", "isFromPantry": true, "notes": null },
        { "name": "Spinach", "amount": 60, "unit": "Gram", "isFromPantry": true, "notes": "roughly chopped" },
        { "name": "Butter", "amount": 1, "unit": "Tablespoon", "isFromPantry": true, "notes": null },
        { "name": "Feta Cheese", "amount": 50, "unit": "Gram", "isFromPantry": false, "notes": "optional" },
        { "name": "Salt", "amount": null, "unit": null, "isFromPantry": false, "notes": "to taste" }
      ],
      "instructions": [
        "Whisk the eggs with a pinch of salt.",
        "Melt the butter in a non-stick pan over medium heat and wilt the spinach.",
        "Pour in the eggs, scatter over the feta, and cook until just set.",
        "Fold the omelette in half and serve."
      ]
    }
  ]
}
```

The same recipe in C#, for fakes and tests:

```csharp
var omelette = new RecipeDto(
    "Spinach and Feta Omelette",
    "A quick breakfast that uses up the spinach before it wilts.",
    Servings: 2, PrepTimeMinutes: 5, CookTimeMinutes: 10, MealType.Breakfast,
    [
        new("Eggs", 4m, "Count", IsFromPantry: true),
        new("Spinach", 60m, "Gram", IsFromPantry: true, Notes: "roughly chopped"),
        new("Butter", 1m, "Tablespoon", IsFromPantry: true),
        new("Feta Cheese", 50m, "Gram", IsFromPantry: false, Notes: "optional"),
        new("Salt", null, null, IsFromPantry: false, Notes: "to taste")
    ],
    ["Whisk the eggs with a pinch of salt.", "Melt the butter ...", "Pour in the eggs ...", "Fold the omelette in half and serve."]);

var fake = RecipeGenerationResult.Succeeded([omelette]);
```

`RecipeContractValidation.ValidateRecipe(omelette)` returns no errors.

## Team Decisions

1. **Recipe identity:** generated recipes have no ID. Should the save flow assign one (e.g. a `Guid` on a saved-recipe entity), or do the pages need one on `RecipeDto` now?
2. **Availability:** "in pantry" currently means only `IsFromPantry`. Should the pages also compare `Amount`/`Unit` with current inventory to show "you have enough" or "you're short", given that units only compare when they are the same `MeasurementUnit`?
3. **Unit conversion:** no conversion exists (e.g. 1 Cup vs 240 Milliliter). Agree whether consumption needs it in Sprint 3 or matches same-unit only.
4. **Additional options:** dietary restrictions and excluded ingredients are not in `RecipeGenerationOptions`. Adding optional fields later won't break the contract.
