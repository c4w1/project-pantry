# Cooking Lane API

How to start a cooking session, what the cooking screen exposes, and what is still to come. Contracts live in `ProjectPantry.Core.Models.Cooking`, services in `ProjectPantry.Core.Services`, view models in `ProjectPantry.Core.ViewModels`. Nothing here depends on WinUI except the page itself and `ScreenAwakeService`.

| Piece | Status |
|---|---|
| Start cooking (`ICookingStarter`, `ICookingSessionStore`, `ICookingNavigator`) | Done |
| Cooking screen: steps, Next/Previous, text size, stop/exit | Done |
| Ingredient checklist (COOK-04), servings scaling (COOK-05) | Planned |
| Inventory deduction and confirmation (COOK-06 to COOK-09) | Planned, contract below |

## How it fits together

```
Recipe screen ──ICookingStarter──▶ ICookingSessionStore (holds the session + current step)
                      │
                      └──ICookingNavigator──▶ CookingModeViewModel / CookingModePage
```

The session lives in the singleton store, not in a view model. View models are transient, so leaving the cooking screen and coming back resumes at the same step.

---

## Starting a session (for recipe screens)

`ICookingStarter` is the only way in. It validates the draft, mints the `SessionId`, stores the session and navigates. Callers never create a session or a `SessionId` themselves.

```csharp
public interface ICookingStarter
{
    CookingStartResult StartCooking(CookingSessionDraft draft, bool discardExisting = false);
    CookingStartResult MarkAsCooked(CookingSessionDraft draft, bool discardExisting = false);
}
```

`MarkAsCooked` skips cooking mode and goes straight to the deduction confirmation (COOK-08, not built yet).

### `CookingSessionDraft`

What the caller builds from its recipe.

| Field | Rule |
|---|---|
| `RecipeId` (`Guid`) | Stable for a given recipe. Never regenerate it per page visit, or resume breaks and the user is asked to discard their own recipe. |
| `RecipeTitle` | Shown on screen. |
| `BaseServings` | Positive. The servings the quantities are written for. |
| `Ingredients` | At least one `RecipeIngredientRequirement`, with unique positive `SequenceNumber`s. |
| `Steps` | At least one `RecipeStep`, with unique positive numbers. |

```csharp
public sealed record RecipeIngredientRequirement(
    int SequenceNumber,
    string IngredientName,   // generalized pantry name, trimmed, max 100 chars: "Cheddar Cheese"
    string DisplayText,      // what the user reads: "2 cups shredded cheddar". Never parsed or matched.
    decimal? Quantity,       // positive when present
    MeasurementUnit? Unit,   // present if and only if Quantity is present
    bool IsOptional = false);

public sealed record RecipeStep(int Number, string Text);
```

Quantity and unit are a pair, so both are set or both are null. A line with a free-text unit ("pinch", "clove") or no amount gets neither. It is displayed but never deducted. No quantity is ever inferred. An amount with no unit means `MeasurementUnit.Count`.

### `CookingStartResult`

| Status | Meaning | Caller should |
|---|---|---|
| `Started` | New session created and shown. | Nothing. |
| `Resumed` | Same recipe was already in progress; its step was kept. | Nothing. |
| `SessionInProgress` | A different recipe is in progress. `BlockingRecipeTitle` names it. | Ask the user, then call again with `discardExisting: true`. |
| `InvalidRecipe` | The draft failed validation. `ValidationErrors` lists why. Nothing was stored. | Show a friendly message. Don't show the raw errors. |
| `NavigationUnavailable` | Session stored, but the destination page isn't registered. | Show an error. `SessionId` is set. |

`IsStarted` is true for `Started` and `Resumed`. Reference caller: `RecipeDetailViewModel` (`StartCookingCommand`, `DiscardAndStartCommand`).

---

## `ICookingSessionStore` (singleton)

Holds one session and its step position, in memory only. Closing the app loses it.

| Member | Purpose |
|---|---|
| `CookingSessionRequest? Current` | The session in progress, or null. |
| `CookingSessionRequest? Get(Guid sessionId)` | The session with that ID, or null. |
| `int CurrentStepNumber` | Contract number of the step being shown. |
| `event EventHandler? Changed` | Raised after any change. Raised on the UI thread. |
| `void Start(CookingSessionRequest session)` | Replaces the current session. Use `ICookingStarter` instead. |
| `void UpdateStep(int stepNumber)` | Moves the step position. |
| `void MarkApplied(Guid sessionId)` / `bool WasApplied(Guid sessionId)` | Records that a session's deductions were applied. |
| `void Clear()` | Discards the session. |

## `ICookingNavigator`

```csharp
bool GoToCookingMode(Guid sessionId);
bool GoToFinishCooking(Guid sessionId);   // COOK-08 confirmation
```

Both return `false` when the destination isn't available yet. The `SessionId` is passed as the navigation parameter, never the session object.

---

## Cooking screen

`CookingModePage` is driven by `CookingModeViewModel`. Navigate to it with a `Guid` session ID (or null to use `Current`).

**Page requirements**
- Resolve the view model before `InitializeComponent()`.
- Forward `OnNavigatedTo(e.Parameter)` to the view model.
- Call `ViewModel.Detach()` in `OnNavigatedFrom`. It releases the screen-awake request and unhooks the store event.
- Handle `ExitRequested` with `Frame.GoBack()`.

**State** (read-only, bindable)

| Property | Meaning |
|---|---|
| `HasSession`, `IsSessionMissing` | Whether a session loaded. Drives the "no session" state. |
| `RecipeTitle`, `ServingsText`, `IngredientCountText` | Header text. |
| `Steps`, `HasSteps` | All steps as `CookingStepViewModel`. |
| `CurrentStep`, `CurrentStepNumber`, `CurrentStepText` | The step being shown. |
| `StepPositionText`, `StepProgress` | "Step 2 of 7", and 0 to 1 for the progress bar. |
| `CanGoPrevious`, `CanGoNext` | Whether the step can move. |
| `IsLargeText`, `StepFontSize`, `TextSizeToggleLabel` | Text size. |
| `IsConfirmingStop` | True while the "stop cooking?" prompt should show. |
| `ErrorMessage`, `HasError` | A user-safe message. |

**Commands**

| Command | Effect |
|---|---|
| `NextStepCommand`, `PreviousStepCommand` | Move one step. Disabled at the ends. Left and Right arrows are bound on the buttons. |
| `ToggleTextSizeCommand` | Switch between normal and large text. |
| `FinishCookingCommand` | Go to the deduction confirmation. Available on any step. |
| `ExitCommand` | Leave the screen and keep the session. |
| `RequestStopCommand`, `CancelStopCommand`, `ConfirmStopCommand` | Stop flow. Confirming clears the session and exits. Nothing is deducted. |

Step movement goes through `ICookingSessionStore.UpdateStep`, and the store's `Changed` event moves the highlight. The view model never sets `CurrentStep` itself.

`IScreenAwakeService.KeepAwake()` returns an `IDisposable` that keeps the display on. The interface is in Core, the implementation in `App/Services`, and `NoOpScreenAwakeService` is the test fake.

---

## Registration

```csharp
// App.xaml.cs, ConfigureServices()
services.AddSingleton<ICookingSessionStore, CookingSessionStore>();
services.AddSingleton<ICookingStarter, CookingStarter>();
services.AddSingleton<ICookingNavigator, CookingNavigator>();
services.AddSingleton<IScreenAwakeService, ScreenAwakeService>();
services.AddTransient<CookingModeViewModel>();

// App/Services/ViewRegistry.cs, RegisterViews()
navigation.Register<CookingModeViewModel, CookingModePage>();
```

A missing `AddTransient<CookingModeViewModel>()` crashes on navigate with exit code `0xC000027B` and no message.

---

## Planned: inventory deduction (COOK-06 to COOK-09)

This is the contract other lanes can build against. Nothing below exists yet.

```csharp
public interface ICookingConsumptionService
{
    Task<CookingConsumptionPlan> BuildPlanAsync(CookingSessionRequest session, int servings, CancellationToken ct = default);
    Task<CookingConsumptionResult> ApplyAsync(CookingConsumptionConfirmation confirmation, CancellationToken ct = default);
}

public sealed record CookingConsumptionConfirmation(CookingConsumptionPlan Plan, DateTimeOffset ConfirmedAtUtc);
```

| Type | Key fields |
|---|---|
| `CookingConsumptionPlan` | `SessionId`, `RecipeId`, `Servings`, `ScaleFactor`, `Lines`, `Issues` |
| `ConsumptionLine` | `IngredientName`, `RequiredQuantity`, `Unit`, `AvailableQuantity`, `ShortfallQuantity`, `Status`, `IncludeInConsumption`, `Allocations` |
| `ConsumptionLineStatus` | `Deductible`, `Partial`, `Missing`, `UnitMismatch`, `NoQuantity`, `NotScalable`, `Excluded` |
| `CookingConsumptionResult` | `Status`, `SessionId`, `Deductions`, `SkippedLines`, `Issues`, `AppliedAtUtc` |
| `CookingConsumptionStatus` | `Applied`, `AlreadyApplied`, `NothingToApply`, `ValidationFailed`, `IdempotencyConflict`, `Failed` |

**Guarantees**
- `BuildPlanAsync` never writes. It is safe to call on every change.
- `ApplyAsync` is the only database write in the cooking lane. It runs in one transaction and commits everything or nothing.
- `ApplyAsync` takes the plan the user actually saw. If inventory changed since, it returns `ValidationFailed` (`PLAN_STALE`) and writes nothing.
- `SessionId` is the idempotency key. Applying the same session twice returns `AlreadyApplied` and deducts nothing. A real second cook is a new session.
- Ticking an ingredient in the cooking checklist is display state only. Whether it is deducted is decided on the confirmation sheet.

**Matching rules**
- Ingredient names match exactly (trimmed, case-insensitive), with no fuzzy matching.
- Units are never converted. A recipe in cups against stock in ounces is a `UnitMismatch`.
- Stock is taken oldest-first by purchase date.
- A row that reaches zero is deleted.
- A partly covered ingredient (`Partial`) deducts what exists and reports the shortfall.
- The service never creates ingredient rows.

**Handoffs**
- The migration owner adds a `CookedMealLedger` table (`SessionId` primary key, `RecipeId`, `Servings`, `Fingerprint`, `AppliedAtUtc`, `DeductionsJson`).
- The inventory lane provides ordered, unit-filtered reads of inventory rows inside a caller-supplied context.

---

## Known gaps

- `FinishCookingCommand` shows an error until the COOK-08 page is registered, because `GoToFinishCooking` returns `false`.
- `RequestStopCommand` sets `IsConfirmingStop`, but the page doesn't show a prompt for it yet.
- No unit conversion, one session at a time, and no persistence across app restarts.