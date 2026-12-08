# Sprint 3 Recipe Generation Contract (AI-01, AI-04)

This contract defines the boundary between the AI step (prompt, generation, and parsing) and the recipe pages that use its output. The types live in `ProjectPantry.Core.Models.Recipes` and `ProjectPantry.Core.Services`. None of them depend on WinUI, a particular AI provider, or EF entities, so a page can be built and tested against a fake `IRecipeGenerationService` that returns these DTOs directly.

## System Boundaries

| Step | Produces | Consumes |
| --- | --- | --- |
| Pantry snapshot (AI-05) | `IReadOnlyList<PantrySnapshotItem>` | Inventory rows through `IInventoryRepository` |
| Recipe options UI (`RecipesPage`) | `RecipeGenerationOptions` | User input |
| Recipe generation (AI-01: prompt, provider, parser) | `RecipeGenerationResult` | `RecipeGenerationRequest`, plus the provider and API key saved in Settings |
| Recipe pages | Display (`RecipesPage`, `RecipeDetailPage`). Saving and cooking mode are still open for a teammate. | `RecipeDto` list from a successful result, or `Failure` + `Message` |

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
| `Network` | No connection, a timeout (90 s), a provider 5xx, or any other unexpected HTTP status (e.g. 400/404 when a model is retired or the key can't use it). | Check the connection and try again, or choose another model in Settings. |
| `EmptyResponse` | The provider answered but returned no text, or declined the request (Anthropic `stop_reason: "refusal"`, OpenAI `refusal`, Gemini safety block); the message says it was declined. | Try again, or change the options. |
| `MalformedResponse` | The reply contained no valid recipe, even after one automatic retry (two requests in total). | Try again, or change the options. |
| `NoUsablePantryData` | The snapshot is empty. No request is sent. | Add pantry items first. |

Only `MalformedResponse` is retried; every other failure is returned straight away. Partial results are still successes: if the AI returns three recipes and one is missing its instructions, that one is dropped and the other two come back. Cancellation is not a failure value: cancelling the token throws `OperationCanceledException`, the same as in sprint 2.

## `IRecipeGenerationService`

```csharp
Task<RecipeGenerationResult> GenerateAsync(RecipeGenerationRequest request, CancellationToken cancellationToken = default);
```

The service reads the selected provider (`UserSettings` key `AiProvider`: `Anthropic`, `OpenAI`, `Google Gemini`, or `LM Studio`), that provider's model (`UserSettings` key `AiModel.<provider>`), and its key (`IApiKeyStorageService`, backed by Windows user-encrypted storage) before every request. LM Studio's key is optional. Gemini and LM Studio also read `AiBaseUrl.<provider>`; defaults are Google's Gemini API and `http://localhost:1234/v1` respectively. The key is never in a DTO, a log, or the database. Custom endpoints must use HTTPS except HTTP loopback; Settings warns that recipe prompts and any key are sent to the configured endpoint. All provider HTTP traffic stays in Core services; ViewModels only call `GenerateAsync` and bind to a loading flag.

## Implementation (Phase 2)

All of this lives in `ProjectPantry.Core.Services` and is registered in `App.xaml.cs`.

| Piece | Type | Notes |
| --- | --- | --- |
| Config (AI-02) | `IAiProviderConfigLoader` / `AiProviderConfigLoader` | Reads `AiProvider` (default `Anthropic`), `AiModel.<provider>` (default: that provider's lowest-cost model) and the Windows user-encrypted key; runs `ApiKeyFormatValidator` (shared with the Settings page). |
| Snapshot (AI-05) | `IPantrySnapshotBuilder` / `PantrySnapshotBuilder` | `IInventoryRepository.GetAllAsync`, skip non-positive quantities, combine same name + unit, soonest expiry first. |
| Prompt (AI-06/10) | `IRecipePromptBuilder` / `RecipePromptBuilder` | "AVAILABLE IN PANTRY" (with "use soon" within 3 days and "expired" flags) and "OPTIONAL ADDITIONS" sections, the options, and the JSON Schema. |
| Providers (AI-03/07) | `IRecipeModelClient`: `AnthropicRecipeClient`, `OpenAiRecipeClient`, `GeminiRecipeClient`, `LmStudioRecipeClient` | Each uses its provider's structured/JSON mode with the same schema. 90 s `HttpClient` timeout; any key goes only in a header. LM Studio uses OpenAI-compatible Chat Completions and requires a loaded model that supports JSON Schema structured output. |
| Parser (AI-08) | `IRecipeResponseParser` / `RecipeResponseParser` | Strips code fences and surrounding prose, reads each recipe and ingredient on its own, repairs or drops bad items. |
| Orchestration (AI-01) | `RecipeGenerationService` | Config → pantry check → prompt → provider → parser, with one retry on a malformed reply. |
| Loading state (AI-09) | `RecipeGenerationViewModel` | `GenerateCommand` / `GenerateCancelCommand`, `IsGenerating` (also drives `IsBusy`), `Recipes` (`RecipeItemViewModel`s, each with its `RecipeDto` in `.Recipe`), `ErrorMessage`, `HasError`, `LastFailure`, `ErrorActionText` / `RunErrorActionCommand`, and the option properties. |
| Pages | `RecipesPage`, `RecipeDetailPage`; `RecipeItemViewModel` (display text: times, counts, ingredient lines, numbered steps), `RecipeDetailViewModel` | Results live only in the cached page's ViewModel, so they survive navigation and are gone when the app closes. The detail page splits ingredients by `IsFromPantry` and doesn't compare amounts with inventory (see Team Decisions). |

### Models

Users pay for requests with their own keys, so Settings lets them choose a model per provider and defaults to the cheapest. The choice is stored in `UserSettings` under `AiModel.<provider>`; it isn't a secret. `AiModelCatalog` holds the list below. A saved model that's no longer offered falls back to the provider's default.

Hosted model IDs and structured-output claims were checked against provider docs on 2026-11-09. No request has been sent to a real provider, so hosted request shapes come from the docs and `FakeHttpMessageHandler` tests. LM Studio's model ID is installation-specific; structured-output support must be confirmed for the selected local model/runtime and is reported as an actionable error if the server rejects the request.

| Provider | Model | Effort sent | Price per million tokens (input / output) |
| --- | --- | --- | --- |
| Anthropic | `claude-haiku-5-5` (default) | `low` | $0.10 / $0.50 |
| Anthropic | `claude-sonnet-5-5` | `low` | $2 / $10 |
| Anthropic | `claude-opus-5-5` | `low` | $4 / $20 |
| OpenAI | `gpt-6-luna` (default) | `low` | $0.10 / $0.50 |
| OpenAI | `gpt-6.1-terra` | `low` | $1 / $5 |
| OpenAI | `gpt-6.1-sol` | `low` | $2 / $10 |
| Google Gemini | `gemini-3.5-flash-lite` (default) | None | $0.30 / $2.50 |
| Google Gemini | `gemini-3.6-flash` | None | $0.75 / $3.75 through 2026-12-31, then $1.50 / $7.50 |
| LM Studio | User-entered loaded model ID | None | Local server; model/runtime dependent |

Request shape per provider:

| Provider | Output mode | Notes |
| --- | --- | --- |
| Anthropic | `output_config.format` json_schema, API version `2026-10-21` | `output_config.effort` carries the effort. Sonnet and Opus also send `fallbacks: "default"` (beta `server-side-fallback-2026-07-01`). Haiku 5.5 sends neither: it has no server-side fallback, so a declined request stays declined and a list of fallback models is a 400. No model gets `temperature`, `top_p` or `top_k`. |
| OpenAI | Chat Completions `response_format` json_schema, `strict: true` | Top-level `reasoning_effort` carries the effort. |
| Google Gemini | `generationConfig.responseMimeType` `application/json` + `responseJsonSchema` | Gemini has no effort parameter. The nearest setting, `thinkingConfig.thinkingLevel`, isn't sent: Flash-Lite already defaults to its lowest level (`minimal`), and 3.6 Flash stays at its default (`medium`). |
| LM Studio | OpenAI-compatible Chat Completions `response_format` json_schema, `strict: true` | Base URL defaults to `http://localhost:1234/v1`. The model ID is entered in Settings and must match a loaded LM Studio model. JSON Schema support depends on that model/runtime; a rejected request is reported with guidance to check compatibility. |

Two models this feature used to send are on their way out, so they're no longer offered:

- `gpt-5-mini` is deprecated and shuts down on 2026-12-11. OpenAI lists `gpt-5.6-terra` as its replacement; the app offers the current GPT-6 models instead, because `gpt-6-luna` is the cheapest.
- `gemini-2.5-flash` is deprecated. Google limits the 2.5 models to existing users, and from 2026-12-01 routes their requests to `gemini-3.5-flash-lite`, which is the new default at the same price.

Google's guides now lead with the Interactions API. `generateContent`, which the app uses, is still documented and isn't marked deprecated.

Sources: Anthropic [structured outputs](https://platform.claude.com/docs/en/build-with-claude/structured-outputs), [effort](https://platform.claude.com/docs/en/build-with-claude/effort), [models](https://platform.claude.com/docs/en/about-claude/models/overview) and [refusals and fallback](https://platform.claude.com/docs/en/build-with-claude/refusals-and-fallback). OpenAI [models](https://developers.openai.com/api/docs/models), [structured outputs](https://developers.openai.com/api/docs/guides/structured-outputs) and [deprecations](https://developers.openai.com/api/docs/deprecations). Gemini [models](https://aistudio.google.com/docs/models), [structured output](https://aistudio.google.com/docs/structured-output), [thinking](https://aistudio.google.com/docs/thinking), [pricing](https://aistudio.google.com/docs/pricing) and [deprecations](https://aistudio.google.com/docs/deprecations).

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
