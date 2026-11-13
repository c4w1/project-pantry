# Cooking Workflow and Inventory Consumption: COOK-01 to COOK-09

**Status:** design and contract, ahead of implementation. This document is the contract publication that CONTRIBUTING requires of a ticket that blocks other lanes — COOK-06…09 block the inventory/persistence lane, and COOK-01 blocks whoever owns recipe management.

**Scope decision up front.** Opening, scaling, or stepping through a recipe never writes to the database. The only write in this lane is `ICookingConsumptionService.ApplyAsync`, called from one explicit **Finish cooking → confirm** action. Everything before that is a computed, discardable preview.

| Ticket | Scope | Delivered by |
|---|---|---|
| COOK-01 | Start cooking from a generated or saved recipe | `StartCookingCommand` on the recipe view models, `ICookingSessionStore`, `CookingSessionRequest` | (NEEDS NAVIGATION)
| COOK-02 | Focused cooking mode view | `CookingModeViewModel`, `CookingModePage`, `IScreenAwakeService` | (DONE)

NEEDS TO BE DONE
| COOK-03 | Step navigation and current-step tracking | `CookingStepViewModel`, `Next`/`Previous`/`GoToStep`, `CurrentStepNumber` persisted on the session |
| COOK-04 | Ingredient checklist | `CookingIngredientItemViewModel.IsChecked` (display state only) |
| COOK-05 | Servings adjustment and quantity scaling | `IRecipeServingScaler`, `RecipeServingScaler`, `ScaledRequirement` |
| COOK-06 | Inventory consumption | `ICookingConsumptionService.ApplyAsync`, `IInventoryConsumptionAdapter` |
| COOK-07 | Validate inventory changes | `ConsumptionLineStatus`, `CookingIssue`, `CookingContractValidation` |
| COOK-08 | Confirm inventory updates | `ICookingConsumptionService.BuildPlanAsync` + `FinishCookingViewModel` confirmation sheet |
| COOK-09 | Prevent duplicate consumption | `CookingSessionId` idempotency key, request fingerprint, `CookedMealLedgerEntity` |

Layout follows the existing split: contracts and records in `ProjectPantry.Core/Models/Cooking/`, services in `ProjectPantry.Core/Services/`, view models in `ProjectPantry.Core/ViewModels/`. The only App-side files are `Views/CookingModePage.xaml(.cs)` and `Services/ScreenAwakeService.cs` (it holds a `DisplayRequest`, which is `Microsoft.UI.*`).

---

## 1. Why this is shaped like INT-04

Receipt import and cooking consumption are the same problem with the sign flipped: a reviewed list of ingredient quantities, matched to `IngredientEntity` rows, committed as one atomic, idempotent, user-confirmed local transaction. Rather than invent a second set of rules, COOK-06…09 reuse INT-04's decisions verbatim:

| INT-04 rule | Applies here as |
|---|---|
| Exact, case-insensitive, trimmed name matching; no fuzzy matching or merging | Recipe ingredient → `IngredientEntity.Name`, same semantics |
| No inferred units or conversions | A recipe line in `Cup` cannot consume an inventory row in `Ounce`; that is a `UnitMismatch`, surfaced to the user |
| `decimal` in the domain, `double` in `InventoryItemEntity`; checked conversion at the adapter boundary | Identical, plus a non-negative check after subtraction |
| One context, one transaction, commit everything or nothing | `ApplyAsync` owns the transaction; repositories stage without saving |
| Idempotency key + deterministic fingerprint + ledger row | `CookingSessionId` + plan fingerprint + `CookedMealLedgerEntity` |
| User confirmation produces the write; the model only proposes | `BuildPlanAsync` proposes, `ApplyAsync(confirmation)` writes |

---

## 2. INT-05 — Cooking Consumption Contract

**Purpose:** represent a cooking session, the scaled ingredient requirements derived from it, the proposed inventory deductions, and the result of applying them — independently of WinUI, of where the recipe came from, and of EF Core.

**Producer / owner:** the cooking lane, through `ICookingConsumptionService`. **Consumers:** cooking mode UI, and (later) any meal-history surface.

**Namespace:** `ProjectPantry.Core.Models.Cooking`. No type here references `Microsoft.UI.*`, EF Core, or an AI provider. A fake `ICookingConsumptionService` returning hand-built plans must be enough to develop and test the whole UI.

### 2.1 Recipe side (input)
The following has already been implemented:
```csharp
using System.Text.Json.Serialization;
using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Recipes;

/// <summary>Meal a recipe is meant for. Serialized by name ("Dinner"). Any means no preference.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MealType>))]
public enum MealType
{
    Any,
    Breakfast,
    Lunch,
    Dinner,
    Snack,
    Dessert
}

/// <summary>
/// One pantry ingredient the AI may use. Quantity and Unit are the stored amount as the user entered it
/// (no conversion); Quantity is always positive. Rows with the same name and unit are combined, keeping
/// the soonest ExpirationDate.
/// </summary>
public sealed record PantrySnapshotItem(
    string Name,
    decimal Quantity,
    MeasurementUnit Unit,
    DateOnly? ExpirationDate = null,
    StorageLocation? StorageLocation = null);

/// <summary>What the user asked for. Null Servings / MaxTotalTimeMinutes means no constraint.</summary>
public sealed record RecipeGenerationOptions(
    int? Servings = null,
    int? MaxTotalTimeMinutes = null,
    MealType MealType = MealType.Any,
    int RecipeCount = 3);

/// <summary>AI-01 input: the pantry snapshot (AI-05 output) plus the user's options.</summary>
public sealed record RecipeGenerationRequest(
    IReadOnlyList<PantrySnapshotItem> Pantry,
    RecipeGenerationOptions Options);

/// <summary>
/// One recipe ingredient. Unit is a <see cref="MeasurementUnit"/> name ("Gram", "Cup") whenever one fits,
/// so it compares directly with pantry rows; otherwise free text ("pinch"), or null for a plain count
/// ("2 eggs" may use "Count" or null). When IsFromPantry is true, Name is the pantry snapshot name exactly.
/// </summary>
public sealed record RecipeIngredientDto(
    string Name,
    decimal? Amount,
    string? Unit,
    bool IsFromPantry,
    string? Notes = null);

/// <summary>AI-04 output: one structured recipe. Instructions are ordered steps without numbering.</summary>
public sealed record RecipeDto(
    string Title,
    string Description,
    int Servings,
    int PrepTimeMinutes,
    int CookTimeMinutes,
    MealType MealType,
    IReadOnlyList<RecipeIngredientDto> Ingredients,
    IReadOnlyList<string> Instructions)
{
    [JsonIgnore]
    public int TotalTimeMinutes => PrepTimeMinutes + CookTimeMinutes;
}

/// <summary>Why recipe generation failed. Every value comes with a message safe to show the user.</summary>
public enum RecipeGenerationFailure
{
    /// <summary>No provider is selected, the provider is unsupported, or no API key is saved for it.</summary>
    MissingApiKey,
    /// <summary>The saved key has the wrong format, or the provider rejected it (401/403).</summary>
    InvalidApiKey,
    /// <summary>The provider returned 429.</summary>
    RateLimited,
    /// <summary>No connection, a timeout, or a provider-side error (5xx).</summary>
    Network,
    /// <summary>The provider answered but returned no text.</summary>
    EmptyResponse,
    /// <summary>The reply had no usable recipe after one retry.</summary>
    MalformedResponse,
    /// <summary>The pantry snapshot has nothing to cook with.</summary>
    NoUsablePantryData
}

/// <summary>
/// AI-01 result. On success Recipes holds at least one valid recipe and Failure is null; on failure
/// Recipes is empty and Message explains it to the user. Never contains the API key.
/// </summary>
public sealed record RecipeGenerationResult(
    IReadOnlyList<RecipeDto> Recipes,
    RecipeGenerationFailure? Failure = null,
    string? Message = null)
{
    public bool Success => Failure is null;

    public static RecipeGenerationResult Succeeded(IReadOnlyList<RecipeDto> recipes) => new(recipes);

    public static RecipeGenerationResult Failed(RecipeGenerationFailure failure, string message) =>
        new([], failure, message);
}

/// <summary>Reusable contract checks; these do not depend on a UI, AI provider, or database.</summary>
public static class RecipeContractValidation
{
    /// <summary>Max length of an ingredient name, matching IngredientEntity.Name.</summary>
    public const int MaxIngredientNameLength = 100;

    public const int MaxRecipeCount = 10;

    public static IReadOnlyList<string> ValidateRequest(RecipeGenerationRequest request)
    {
        var errors = new List<string>();
        if (request.Pantry is null) errors.Add("Pantry is required.");
        else
        {
            foreach (var item in request.Pantry)
            {
                if (string.IsNullOrWhiteSpace(item.Name)) errors.Add("Pantry item names are required.");
                if (item.Quantity <= 0) errors.Add($"Pantry item '{item.Name}': Quantity must be greater than zero.");
            }
        }

        if (request.Options is null) errors.Add("Options are required.");
        else
        {
            if (request.Options.Servings is <= 0) errors.Add("Servings must be positive when provided.");
            if (request.Options.MaxTotalTimeMinutes is <= 0) errors.Add("MaxTotalTimeMinutes must be positive when provided.");
            if (request.Options.RecipeCount is < 1 or > MaxRecipeCount)
                errors.Add($"RecipeCount must be between 1 and {MaxRecipeCount}.");
        }
        return errors;
    }

    public static IReadOnlyList<string> ValidateRecipe(RecipeDto recipe)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(recipe.Title)) errors.Add("Title is required.");
        if (recipe.Description is null) errors.Add("Description must not be null.");
        if (recipe.Servings <= 0) errors.Add("Servings must be positive.");
        if (recipe.PrepTimeMinutes < 0) errors.Add("PrepTimeMinutes must not be negative.");
        if (recipe.CookTimeMinutes < 0) errors.Add("CookTimeMinutes must not be negative.");
        if (recipe.Ingredients is null || recipe.Ingredients.Count == 0) errors.Add("At least one ingredient is required.");
        else
        {
            foreach (var ingredient in recipe.Ingredients)
                errors.AddRange(ValidateIngredient(ingredient).Select(error => $"Ingredient '{ingredient.Name}': {error}"));
        }
        if (recipe.Instructions is null || recipe.Instructions.Count == 0) errors.Add("At least one instruction is required.");
        else if (recipe.Instructions.Any(string.IsNullOrWhiteSpace)) errors.Add("Instructions must not contain blank steps.");
        return errors;
    }

    public static IReadOnlyList<string> ValidateIngredient(RecipeIngredientDto ingredient)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ingredient.Name)) errors.Add("Name is required.");
        else if (ingredient.Name.Length > MaxIngredientNameLength)
            errors.Add($"Name must not exceed {MaxIngredientNameLength} characters.");
        if (ingredient.Amount is <= 0) errors.Add("Amount must be greater than zero when provided.");
        if (ingredient.Unit is not null && string.IsNullOrWhiteSpace(ingredient.Unit)) errors.Add("Unit must not be blank when provided.");
        return errors;
    }
}
```

Below this point is a suggested implementation, though this does not need to be strictly followed
```csharp
public sealed record RecipeIngredientRequirement(
    int SequenceNumber,          // positive, unique within the session
    string IngredientName,       // generalized pantry name, max 100 chars
    string DisplayText,          // "2 cups shredded cheddar, packed" — shown verbatim
    decimal? Quantity,           // positive when present
    MeasurementUnit? Unit,       // present iff Quantity is present
    bool IsOptional = false);

public sealed record RecipeStep(int Number, string Text);   // Number positive and unique

public sealed record CookingSessionRequest(
    Guid SessionId,              // non-empty; the idempotency key (see COOK-09)
    Guid RecipeId,
    string RecipeTitle,
    int BaseServings,            // positive; the servings the quantities are written for
    IReadOnlyList<RecipeIngredientRequirement> Ingredients,
    IReadOnlyList<RecipeStep> Steps);
```

| Field | Required? | Meaning / validation |
|---|---|---|
| `SessionId` | Yes | Non-empty. One cooking attempt. Reused for a **retry** of the same apply; a genuinely new cook of the same recipe gets a **new** one. See COOK-09. |
| `RecipeId` | Yes | Non-empty link to the source recipe, saved or generated. |
| `BaseServings` | Yes | Positive. If a source has no servings, the recipe lane supplies `1` and the scaler is disabled for that session (see COOK-05). |
| `Ingredients` | Yes | At least one; unique positive `SequenceNumber`s. |
| `IngredientName` | Yes | Trimmed, non-empty, ≤ 100 chars to fit `IngredientEntity.Name`. The **generalized pantry name**, matching INT-02's naming policy — "Cheddar Cheese", not "2 cups shredded sharp cheddar". |
| `DisplayText` | Yes | What the user reads in the checklist. Never parsed, never matched against anything. |
| `Quantity` / `Unit` | Optional pair | Both present or both absent, quantity strictly positive. **No quantity is inferred** — "a pinch of salt" stays null, exactly as INT-02 refuses to invent receipt quantities. |
| `IsOptional` | No | Pre-unticked in the checklist and excluded from the plan by default; the user may opt it back in. |
| `Steps` | Yes | At least one; unique positive numbers, rendered in `Number` order. |

### 2.2 Plan side (proposal — COOK-07, COOK-08)

```csharp
public enum ConsumptionLineStatus
{
    Deductible,          // fully covered by matching inventory rows
    Partial,             // ingredient exists in a compatible unit, but not enough
    Missing,             // no IngredientEntity row, or no inventory rows at all
    UnitMismatch,        // ingredient exists, but no row shares the required unit
    NoQuantity,          // recipe line has no quantity/unit — never deductible
    NotScalable,         // scaled session, but this line could not be scaled safely
    Excluded             // user unticked it, or it is optional and untouched
}

public sealed record InventoryAllocation(
    int InventoryItemId,
    decimal QuantityBefore,
    decimal QuantityTaken,      // positive, ≤ QuantityBefore
    decimal QuantityAfter,      // QuantityBefore − QuantityTaken, never negative
    DateOnly? PurchaseDate);

public sealed record ConsumptionLine(
    int SequenceNumber,
    string IngredientName,
    int? IngredientId,
    decimal? RequiredQuantity,       // after scaling
    MeasurementUnit? Unit,
    decimal AvailableQuantity,       // sum of matching rows in the required unit
    decimal ShortfallQuantity,       // max(0, required − available); 0 when Deductible
    ConsumptionLineStatus Status,
    bool IncludeInConsumption,       // user decision; true only for Deductible/Partial
    IReadOnlyList<InventoryAllocation> Allocations,
    IReadOnlyList<CookingIssue> Issues);

public sealed record CookingConsumptionPlan(
    Guid SessionId,
    Guid RecipeId,
    int Servings,                    // the servings the plan was computed for
    decimal ScaleFactor,
    IReadOnlyList<ConsumptionLine> Lines,
    IReadOnlyList<CookingIssue> Issues);
```

**`BuildPlanAsync` performs no writes.** It is safe to call on every servings change, on every tick of the checklist, and on a page revisit. It takes a `CancellationToken` and honours it.

`IncludeInConsumption` defaults to `true` for `Deductible` and `Partial` lines that are not optional, and `false` for everything else. It is allowed to be `true` **only** when `Status` is `Deductible` or `Partial`; any other combination makes the plan invalid. This mirrors INT-02's rule that `IncludeInInventory` is allowed only for `Classified`/`UserCorrected`.

`Allocations` is the audit trail of the proposal and is what the confirmation sheet renders. For a `Partial` line it contains the allocations that *would* be taken (everything available), and `ShortfallQuantity` says what is still missing.

### 2.3 Result side (COOK-06)

```csharp
public enum CookingConsumptionStatus
{
    Applied, AlreadyApplied, NothingToApply,
    ValidationFailed, IdempotencyConflict, Failed
}

public sealed record AppliedDeduction(
    int SequenceNumber, string IngredientName, int IngredientId,
    decimal QuantityDeducted, MeasurementUnit Unit,
    IReadOnlyList<InventoryAllocation> Allocations,
    bool InventoryRowRemoved);

public sealed record CookingConsumptionResult(
    CookingConsumptionStatus Status,
    Guid SessionId,
    IReadOnlyList<AppliedDeduction> Deductions,
    IReadOnlyList<ConsumptionLine> SkippedLines,
    IReadOnlyList<CookingIssue> Issues,
    DateTimeOffset? AppliedAtUtc);

public sealed record CookingIssue(
    string Code,                 // stable, machine-readable: INSUFFICIENT_QUANTITY, …
    string Message,              // developer-facing; the UI maps Code to friendly text
    int? SequenceNumber);
```

Issue codes in use: `INGREDIENT_NOT_FOUND`, `NO_INVENTORY_ROWS`, `INSUFFICIENT_QUANTITY`, `UNIT_MISMATCH`, `NO_QUANTITY_ON_RECIPE`, `NOT_SCALABLE`, `QUANTITY_RANGE`, `PLAN_STALE`, `SESSION_ALREADY_APPLIED`, `SESSION_CONFLICT`, `PERSISTENCE_FAILED`.

### 2.4 Service interfaces

```csharp
public interface ICookingConsumptionService
{
    Task<CookingConsumptionPlan> BuildPlanAsync(
        CookingSessionRequest session, int servings, CancellationToken ct = default);

    Task<CookingConsumptionResult> ApplyAsync(
        CookingConsumptionConfirmation confirmation, CancellationToken ct = default);
}

public sealed record CookingConsumptionConfirmation(
    CookingConsumptionPlan Plan,
    DateTimeOffset ConfirmedAtUtc);
```

`ApplyAsync` takes the **plan the user actually saw**, not the session. That is what makes COOK-08 a real confirmation rather than a dialog in front of a recomputation: the service re-reads inventory inside its transaction, re-derives the plan, and compares the fingerprint. If inventory changed underneath the user between preview and confirm, it returns `ValidationFailed` with `PLAN_STALE` and writes nothing, and the UI rebuilds the plan and asks again.

```csharp
public interface IRecipeServingScaler
{
    ScalingOutcome Scale(IReadOnlyList<RecipeIngredientRequirement> ingredients,
                         int baseServings, int targetServings);
}

public interface ICookingSessionStore          // singleton; see COOK-01
{
    CookingSessionRequest? Current { get; }
    void Start(CookingSessionRequest session);
    void UpdateStep(int stepNumber);
    void MarkApplied(Guid sessionId);
    bool WasApplied(Guid sessionId);
    void Clear();
}

public interface IScreenAwakeService           // interface Core-side, impl App-side
{
    IDisposable KeepAwake();
}
```

`IScreenAwakeService` is the documented split case for this lane, exactly like `INavigationService`: the interface is in `Core/Services/` because `CookingModeViewModel` consumes it; the implementation holds a WinUI `DisplayRequest` and therefore lives in `App/Services/`. Tests use a no-op fake.

---

## 3. COOK-01 — Start cooking

A **Start cooking** command on the recipe detail / generated-recipe view models:

```csharp
_sessionStore.Start(session);
_navigation.NavigateTo<CookingModeViewModel>(session.SessionId);
```

Three deliberate choices:

1. **The session is built by the recipe lane, not the cooking lane.** Whoever owns the recipe model converts it to `CookingSessionRequest` and is responsible for supplying generalized `IngredientName`s. The cooking lane never parses recipe text.
2. **Navigation carries the `SessionId`, not the whole object.** UI-08 recorded that Back returns to a *new* view model because view models are transient, and the OCR edits are lost. The same trap applies harder here — losing the current step mid-recipe is worse than losing a scan. The singleton `ICookingSessionStore` holds the session; the parameter is just a key, so Back-then-forward restores the step index and checklist.
3. **`SessionId` is created once, at Start.** Not at confirm time, not per navigation. This is the whole of COOK-09's guarantee and it has to be minted at the earliest point.

`StartCookingCommand` is disabled when the recipe has no steps, or when `ICookingSessionStore.Current` is an unapplied session for a different recipe — starting a second cook silently discarding the first is the kind of state loss that generates bug reports. Offer **Discard and start** explicitly.

---

## 4. COOK-02 / COOK-03 / COOK-04 — the cooking view

`CookingModePage` is a flat, high-contrast, large-type layout: title, servings control, step body, step navigation, and a collapsible ingredient checklist. It implements `INavigationAware` and resolves its view model before `InitializeComponent()` like every other page.

**Step navigation (COOK-03).** `CurrentStepNumber` is one-based and clamped. `NextStepCommand` / `PreviousStepCommand` are gated by `CanGoNext` / `CanGoPrevious`; a step list is also shown so the user can jump. Every change calls `_sessionStore.UpdateStep`, so the position survives navigation and app-level back. Keyboard: `Left`/`Right` and `Space` map to previous/next; `KeyboardAccelerator`s are page-side, the commands are Core-side and unit-tested directly.

The last step swaps the Next button for **Finish cooking**, which opens the COOK-08 confirmation. Finishing is reachable from any step — the user may well have cooked the last three steps from memory.

**Checklist (COOK-04).** One row per requirement, showing `DisplayText`, a tick box, and a pantry badge computed from the current plan (`In pantry` / `Only 1 cup left` / `Not in pantry` / `Can't match units`). The checklist serves two jobs and only one of them touches data:

- **Ticking a box is display state.** `IsChecked` never affects the deduction. Checking off "add salt" as you cook must not mean "take salt out of my pantry".
- **`IncludeInConsumption` is a separate control**, shown only in the confirmation sheet (COOK-08), where the user is making an inventory decision rather than a cooking one.

Keeping those two flags visually and structurally apart is the single most important UI decision in this lane. Collapsing them into one tick box is how a user ends up with an empty pantry because they were conscientious about checking boxes.

Pantry badges come from a debounced `BuildPlanAsync` (250 ms, cancelling the previous call). If the call fails, the badges are hidden, the failure is logged, and cooking continues — the same failure-tolerant posture as `IIngredientSuggestionService`.

---

## 5. COOK-05 — Servings adjustment

`Servings` is a number box with `−` / `+`, bounded 1…99, defaulting to `BaseServings`. `ScaleFactor = targetServings / baseServings` as a `decimal`.

| Line | Scaled? | Result |
|---|---|---|
| Quantity and unit present | Yes | `round(Quantity × ScaleFactor, 3)`, `MidpointRounding.AwayFromZero` |
| Quantity absent ("to taste", "a pinch") | No | Passed through unchanged, `NotScalable`, flagged in the UI with "adjust to taste" |
| `ScaleFactor == 1` | No-op | Everything passes through; status unchanged |
| Scaled result < 0.001 in its unit | No | `NotScalable`, `IncludeInConsumption = false` — a deduction smaller than the stored precision is noise |
| `BaseServings` was defaulted to 1 by the recipe lane | Disabled | The servings control is hidden entirely for that session |

Three rules worth stating plainly, because they are where scaling features usually go wrong:

1. **Scaling is applied to the requirement, never to the recipe text.** `DisplayText` is left alone and the scaled quantity is shown next to it ("2 cups → **3 cups**"). Rewriting prose is an AI feature and is out of scope.
2. **No unit is changed while scaling.** 0.5 × 1 Cup stays `0.5 Cup`; it does not become `8 Tablespoon`. Unit conversion is explicitly deferred (team decision #5 in `sprint2-integration-contracts.md`), and a conversion introduced here would silently become the project's conversion table.
3. **Rounding happens once, at scale time**, and the rounded value is what is previewed *and* deducted. Previewing a rounded number and deducting an unrounded one is a reconciliation bug waiting to happen.

Scaling is pure, synchronous, and database-free — `RecipeServingScalerTests` covers it without any fixture or context.

---

## 6. COOK-06 / COOK-07 — Building and applying the plan

### 6.1 Matching and allocation

For each included requirement with a quantity:

1. **Resolve the ingredient.** Exact, trimmed, case-insensitive match against `IngredientEntity.Name`, the same semantics INT-04 fixed for import. No fuzzy matching, no merging of different names. No match → `Missing` / `INGREDIENT_NOT_FOUND`. **The service never creates an ingredient row** — INT-04's open team decision #3 is about *import*; cooking has no reason to create pantry rows at all.
2. **Select inventory rows** for that ingredient **whose unit equals the required unit**. Rows in other units are ignored, not converted. If rows exist but none match the unit → `UnitMismatch` / `UNIT_MISMATCH`, listing the units actually held.
3. **Allocate oldest-first** by `PurchaseDate` (nulls last, then by ID for determinism), taking whole rows until the requirement is met and a partial amount from the last one. Oldest-first is the only ordering consistent with the product's expiration-aware goal, and it makes allocation deterministic, which COOK-09's fingerprint depends on.
4. **Sum.** Available ≥ required → `Deductible`. 0 < available < required → `Partial`, with `ShortfallQuantity` set. Available = 0 → `Missing` / `NO_INVENTORY_ROWS`.

A `Partial` line is **not** an error and does not block finishing. The user genuinely cooked with what they had; deducting what existed and reporting the shortfall is the honest outcome. The confirmation sheet states it in those terms ("Takes all 1 cup you have — 1 cup short") and the line stays included unless the user unticks it.

### 6.2 Applying

`ApplyAsync` runs in **one `PantryDbContext` and one transaction**, as INT-04 requires of its importer, and for the same reason: the existing repositories open independent contexts and cannot give this guarantee on their own.

1. Re-read every allocated inventory row inside the transaction and re-derive the plan.
2. Compare the re-derived fingerprint with the confirmed plan's. Mismatch → `ValidationFailed` + `PLAN_STALE`, roll back, no writes.
3. Check the ledger (§7).
4. For each included line, subtract. A row reaching exactly zero is **deleted**, and `InventoryRowRemoved` reports it; purchase history retains the purchase and its FK nulls out, which INT-04 already specifies. Rows never go negative — a computed negative is a bug, so it throws rather than clamping, the transaction rolls back, and the result is `Failed`.
5. Convert `decimal` → `double` at the entity boundary with a checked, range-validated conversion, and assert non-negative after assignment. Same boundary rule as INT-04, same `QUANTITY_RANGE` issue code.
6. Write the ledger row, `SaveChangesAsync`, commit.

Any unexpected storage failure rolls back everything and returns `Failed`. Nothing partial is ever committed: a half-deducted recipe is worse than an undeducted one, because the user has no way to tell which half.

A plan whose every line is excluded, missing, or quantity-less returns `NothingToApply` — the user still gets "Marked as cooked. Nothing was deducted," and a ledger row is still written, so COOK-09 holds for that case too.

### 6.3 Why validation lives in the service, not the view model

`CookingContractValidation.ValidateSession`, `ValidatePlan` and `ValidateConfirmation` are deterministic, dependency-free checks in Core, mirroring `ReceiptContractValidation`. The view model calls them to gate the confirm button; the service calls them at its boundary and returns a typed `ValidationFailed` rather than throwing. A fake service used in UI tests gets the same validation for free.

---

## 7. COOK-09 — Preventing duplicate consumption

Four independent layers, because any one of them alone has a hole.

**1. The idempotency key.** `SessionId` is minted once at Start. `ApplyAsync` writes a `CookedMealLedgerEntity` row with a unique constraint on `SessionId`, inside the same transaction as the deductions. Because the ledger row and the deductions commit together, a rollback leaves no marker and a genuine retry can safely try again. **Do not mint a new `SessionId` to retry a failed apply** — that is precisely the bug the ledger exists to prevent, and it is the same instruction INT-04 gives for `ImportId`.

**2. The fingerprint.** A deterministic SHA-256 over the canonical plan: session ID, recipe ID, servings, and the included lines sorted by sequence number, each as `(name, quantity, unit, allocations sorted by inventory item ID)`. Decimals are canonicalized to invariant fixed-point strings before hashing, so `2.0` and `2.00` hash identically.

| Situation | Status | Writes? |
|---|---|---|
| Same `SessionId`, same fingerprint | `AlreadyApplied` | None. Returns the original `AppliedAtUtc` and deductions from the ledger. |
| Same `SessionId`, different fingerprint | `IdempotencyConflict` | None. The user changed servings or exclusions after a successful apply. |
| New `SessionId` | Normal path | Applies. |

**3. The session store.** `MarkApplied(sessionId)` is set on `Applied`/`AlreadyApplied`. `FinishCookingCommand` is disabled while running and once applied; the page shows an applied summary instead of the confirm button. This stops the double-click and the "press it again because nothing visibly happened" case before it reaches the database.

**4. Deliberate re-cook.** Cooking the same recipe again tomorrow is legitimate and **must** work. It is a new cooking session with a new `SessionId` — reached by starting cooking again from the recipe, never by pressing Finish twice. If a user tries to re-finish an applied session, the UI says "Already deducted at 6:42 PM. Start cooking again to make another batch," which is both the honest message and the correct path.

---

## 8. COOK-08 — The confirmation sheet

Shown by **Finish cooking**, before any write, built from the current `CookingConsumptionPlan`.

- **Header:** "Deduct these from your pantry?" with the recipe title and servings.
- **One row per line:** ingredient, amount to deduct, and the effect — "Cheddar Cheese · 2 cups · 3 cups → 1 cup". Rows reaching zero are marked "uses the last of it".
- **Problem rows are grouped and plain-spoken**, never silently dropped: `Partial` ("takes all 1 cup you have, 1 cup short"), `Missing` ("not in your pantry — nothing to deduct"), `UnitMismatch` ("you have 16 oz, recipe asks for cups — can't convert yet"), `NoQuantity` ("no amount given").
- **Per-row tick boxes** control `IncludeInConsumption`, enabled only for `Deductible` and `Partial` rows.
- **Two buttons:** **Deduct and finish** (primary) and **Finish without deducting** (which marks the session applied with an empty deduction set, so COOK-09 still holds). Cancel returns to cooking with every bit of state intact.
- **After applying:** a summary of what changed, with `AlreadyApplied` rendering identically plus "already deducted at …". Failures show a friendly message; `ErrorCode`, exception text, and stack traces go to the log only, per the APP-06 rules.

The sheet never shows a spinner over a completed write. `ApplyAsync` is awaited with the button disabled, and the result replaces the sheet body.

---

## 9. Files, DI, and persistence

### 9.1 New files

CURRENTLY, the files for COOK-1 have been completed

| File | Project | Purpose |
|---|---|---|
| `Models/Cooking/CookingContracts.cs` | Core | All INT-05 records and enums |
| `Models/Cooking/CookingContractValidation.cs` | Core | Deterministic validation | 
| `Services/ICookingConsumptionService.cs` | Core | Contract |
| `Services/CookingConsumptionService.cs` | Core | Plan building, transaction, ledger |
| `Services/IInventoryConsumptionAdapter.cs` / `.cs` | Core | `decimal`↔`double` boundary, row allocation and deletion |
| `Services/IRecipeServingScaler.cs` / `RecipeServingScaler.cs` | Core | COOK-05 |
| `Services/ICookingSessionStore.cs` / `CookingSessionStore.cs` | Core | COOK-01 session state |
| `Services/IScreenAwakeService.cs` | Core | Interface only |
| `Services/ScreenAwakeService.cs` | App | `DisplayRequest` wrapper |
| `ViewModels/CookingModeViewModel.cs` | Core | COOK-02…05 |
| `ViewModels/CookingIngredientItemViewModel.cs` | Core | COOK-04 rows |
| `ViewModels/FinishCookingViewModel.cs` | Core | COOK-08 |
| `Views/CookingModePage.xaml(.cs)` | App | Layout and keyboard accelerators |
| `Data/Entities/CookedMealLedgerEntity.cs` | Core | COOK-09 ledger |

### 9.2 Registrations (the only changes to shared files)

```csharp
// App.xaml.cs, ConfigureServices()
services.AddSingleton<ICookingSessionStore, CookingSessionStore>();
services.AddSingleton<IRecipeServingScaler, RecipeServingScaler>();
services.AddSingleton<IInventoryConsumptionAdapter, InventoryConsumptionAdapter>();
services.AddSingleton<ICookingConsumptionService, CookingConsumptionService>();
services.AddSingleton<IScreenAwakeService, ScreenAwakeService>();
services.AddTransient<CookingModeViewModel>();
services.AddTransient<FinishCookingViewModel>();

// App/Services/ViewRegistry.cs, RegisterViews()
navigation.Register<CookingModeViewModel, CookingModePage>();
```

One line per destination, no conditionals, so the registry stays merge-tolerant. Every constructor here is cheap — the session store allocates a field, the service takes `IDbContextFactory<PantryDbContext>` and `ILogger<T>` and opens nothing — because `ValidateOnBuild` constructs the whole graph in the `App` constructor.

`ICookingSessionStore` is a **singleton holding mutable state**, which is unusual in this codebase and is the deliberate answer to the transient-view-model Back problem. It holds one session, in memory, and is cleared on apply or on an explicit discard. It is not a cache and must not grow into one.

### 9.3 Migration

COOK-09 needs one table, owned by whoever owns the Sprint 2 purchase-history / import-ledger migration — the same owner, the same sprint, and the same shape of problem (team decision #4). Folding it into that migration avoids two people writing two ledgers:

```
CookedMealLedger(
  SessionId   TEXT PRIMARY KEY,
  RecipeId    TEXT NOT NULL,
  Servings    INTEGER NOT NULL,
  Fingerprint TEXT NOT NULL,
  AppliedAtUtc TEXT NOT NULL,
  DeductionsJson TEXT NOT NULL)      -- canonical AppliedDeduction list, for AlreadyApplied replay
```

`DeductionsJson` is what lets `AlreadyApplied` return the original deductions without a history table. It is a serialized contract record, camelCase, `System.Text.Json`, same as the receipt contracts. If a real cooking-history feature lands later it supersedes this column; it is explicitly not a general-purpose history store, and this sprint does not need one.

---

## 10. Logging

Per APP-06: inject `ILogger<T>`, message templates with named placeholders, exception first.

| Event | Level | Contents |
|---|---|---|
| Cooking session started | Information | `SessionId`, `RecipeId`, ingredient count, step count |
| Plan built | Debug | `SessionId`, servings, counts by `ConsumptionLineStatus` |
| Plan stale at confirm | Warning | `SessionId`, affected sequence numbers |
| Consumption applied | Information | `SessionId`, line count, rows updated, rows removed |
| `AlreadyApplied` / `IdempotencyConflict` | Warning | `SessionId`, original `AppliedAtUtc` |
| Apply failed, rolled back | Error | Exception, `SessionId` |
| Scaling produced a non-scalable line | Debug | `SessionId`, sequence number, reason |

IDs and counts only. No recipe text, no ingredient names in error logs where an ID will do, and nothing from the forbidden list (keys, image bytes, receipt text, full paths).

---

## 11. Tests

Everything except `CookingModePage` and `ScreenAwakeService` is Core and therefore CI-tested on Linux.

| File | Covers |
|---|---|
| `Models/CookingContractTests` | Record round trips, camelCase JSON, validation of every required field, quantity/unit pairing, `IncludeInConsumption` status rule, fingerprint determinism and decimal canonicalization |
| `Services/RecipeServingScalerTests` | Scale up/down, factor 1, null quantities, rounding and midpoint behaviour, sub-threshold results, disabled scaling, no unit changes |
| `Services/CookingConsumptionServiceTests` (SQLite temp file) | Exact-name matching, unit filtering, oldest-first allocation, `Deductible`/`Partial`/`Missing`/`UnitMismatch`, zero-row deletion, never-negative guard, `decimal`↔`double` boundary and range failure, rollback on failure, `BuildPlanAsync` writes nothing, cancellation |
| `Services/CookingIdempotencyTests` | Apply twice → `AlreadyApplied` with the original deductions; changed plan → `IdempotencyConflict`; failed apply leaves no ledger row and retry succeeds; new session re-deducts; `NothingToApply` still writes a ledger row |
| `Services/CookingSessionStoreTests` | Start/replace/clear, step persistence, `WasApplied` |
| `ViewModels/CookingModeViewModelTests` | Step bounds and commands, step persisted to the store, checklist ticks not affecting the plan, servings changes rebuilding the plan, debounce cancelling the previous call, plan failure leaving cooking usable, missing-session error state, busy and empty states |
| `ViewModels/FinishCookingViewModelTests` | Row text per status, tick boxes enabled only where allowed, confirm disabled while running and after applying, stale-plan rebuild path, "finish without deducting", friendly errors with no diagnostic leak |

Fakes: `FakeCookingConsumptionService` (returns canned plans and results, the UI-side test double every other lane can reuse) and `NoOpScreenAwakeService`. Database tests use a per-test temp SQLite file, never `%LOCALAPPDATA%`.

```powershell
dotnet build src\ProjectPantry.Core
dotnet test  tests\ProjectPantry.Tests
docker build -t pantry-tests .
```

**Manual checks (need the running app):** start cooking from a saved recipe; step forward and back and confirm the step survives navigating away and back; tick checklist boxes and confirm the confirmation sheet is unaffected; change servings and confirm quantities scale and "to taste" lines do not; finish with a partially-stocked ingredient and read the shortfall wording; confirm and verify the pantry rows in the inventory page; press Finish again and confirm `AlreadyApplied`; start the same recipe again and confirm a second deduction is possible.

---

## 12. Known limitations and handoffs

**Handoffs needed**

1. **Recipe lane:** supply `CookingSessionRequest` with generalized `IngredientName`s and a real `BaseServings`. If recipe ingredients are free text at this point, the conversion belongs there, and the quality of COOK-06 is bounded by it.
2. **Migration owner (Sprint 2 team decision #4):** add `CookedMealLedger` to the purchase-history / import-ledger migration.
3. **Inventory lane:** the consumption adapter needs ordered, unit-filtered reads of `InventoryItemEntity` by ingredient within a caller-supplied context — the same staged, non-committing pattern `IPurchaseHistoryRepository.StageImportAsync` uses for INT-04. The transaction stays with `ICookingConsumptionService`.
4. **UI-04 (shared styles):** `PantryNumberBoxStyle` is still broken (`BasedOn="{StaticResource DefaultNumberBoxStyle}"`, a key that does not exist in this WinUI version, producing a stowed exception during navigation). The servings control uses the default NumberBox style until that is fixed.

**Limitations**

- **No unit conversion.** A recipe in cups against inventory in ounces is reported, not converted. This is the single largest practical gap and is deferred by an existing team decision; a conversion table is its own ticket with its own tests.
- **Exact-name matching only.** "Cheddar Cheese" and "Sharp Cheddar" are different ingredients, as everywhere else in this codebase.
- **One session at a time.** Cooking two recipes simultaneously is not supported; starting a second prompts to discard the first.
- **No cooking history.** The ledger stores enough to make COOK-09 correct and nothing more. A history view is explicitly out of sprint scope.
- **No undo.** Applying is final; the user corrects by editing inventory. An undo would need the inverse transaction and the ledger to record pre-state, which the `DeductionsJson` column already happens to contain — a reasonable next ticket, not this one.
- **Session state is in memory.** Closing the app mid-recipe loses the step position and checklist. Persisting it is a small addition to the ledger table if the team wants it.
- **Partial deductions are silent about cause.** "You were 1 cup short" does not record *why* (never bought, already used, bad import). Diagnosing that needs purchase history, which INT-04 is building.

## 13. Open questions for the team

1. **Zero rows: delete or keep at zero?** This document deletes them, consistent with INT-04's FK-nulling rule. Keeping them at zero would preserve a "you used to have this" signal for the expiration/suggestion lane. Decide before the migration lands.
2. **Should `Partial` lines deduct by default?** Currently yes, because it matches what physically happened. The alternative — require an explicit tick — is safer but noisier.
3. **Optional ingredients:** excluded by default here. Confirm that matches how the recipe lane marks them.
4. **Rounding precision (3 dp) and the 0.001 floor** are placeholders chosen to sit under `InventoryItemEntity`'s storage precision. Confirm against whatever precision the inventory UI displays.
5. **Does "mark as cooked" need to work without a cooking session** (straight from a recipe card, no cooking mode)? If yes, it is the same `BuildPlanAsync`/confirm/`ApplyAsync` path with a session minted on the spot — cheap now, awkward to retrofit later.