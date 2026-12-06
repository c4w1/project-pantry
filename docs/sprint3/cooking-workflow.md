# Cooking Lane API

How to start a cooking session and what finishing one does to the pantry. Contracts are in `ProjectPantry.Core.Models.Cooking`, services in `ProjectPantry.Core.Services`, view models in `ProjectPantry.Core.ViewModels`. Nothing here depends on WinUI except the pages and `ScreenAwakeService`.

```
Recipe screen ──ICookingStarter──▶ ICookingSessionStore ──▶ CookingModePage
                                    (session + step, in memory)     │ Finish cooking
                                                                    ▼
                                              dialog ──ICookingConsumptionService.ApplyAsync──▶ pantry
```

Opening, stepping through, or leaving a recipe never writes to the database. The only write is `ApplyAsync`, called when the user confirms the finish dialog.

---

## Start a session

`ICookingStarter` is the only way in. It validates the draft, mints the `SessionId`, stores the session and navigates. Callers never create a `SessionId`.

```csharp
CookingStartResult StartCooking(CookingSessionDraft draft, bool discardExisting = false);
```

**`CookingSessionDraft`**

| Field | Rule |
|---|---|
| `RecipeId` | Stable for a given recipe. Never regenerate it per visit, or resume breaks. |
| `RecipeTitle` | Shown on screen. |
| `Ingredients` | At least one `RecipeIngredientRequirement`, unique positive `SequenceNumber`s. |
| `Steps` | At least one `RecipeStep`, unique positive numbers. |
| `BaseServings` | Optional. Positive when given. |

```csharp
public sealed record RecipeIngredientRequirement(
    int SequenceNumber,
    string IngredientName,   // generalized pantry name, max 100 chars: "Cheddar Cheese"
    string DisplayText,      // what the user reads: "2 cups shredded cheddar"; never parsed
    decimal? Quantity,       // positive when present
    MeasurementUnit? Unit,   // present if and only if Quantity is present
    bool IsOptional = false);
```

Quantity and unit are both set or both null. A line with no amount ("to taste", "a pinch") is shown but never deducted. No quantity is inferred.

**`CookingStartResult.Status`**

| Status | Caller should |
|---|---|
| `Started`, `Resumed` | Nothing. |
| `SessionInProgress` | Ask the user, then call again with `discardExisting: true`. `BlockingRecipeTitle` names the other recipe. |
| `InvalidRecipe` | Show a friendly message. Don't show `ValidationErrors`. |
| `NavigationUnavailable` | Show an error. The session is stored. |

Reference caller: `RecipeDetailViewModel`.

---

## `ICookingSessionStore` (singleton, in memory)

Holds one session and its step position. Closing the app loses it.

| Member | Purpose |
|---|---|
| `Current`, `Get(sessionId)` | The session in progress, or null. |
| `CurrentStepNumber`, `UpdateStep(n)` | The step shown, and moving it. |
| `Changed` | Raised on the UI thread after any change. |
| `MarkApplied(sessionId)`, `WasApplied(sessionId)` | Records that a session's deductions were applied. |
| `Clear()` | Discards the session. |

---

## Cooking screen

`CookingModePage` is driven by `CookingModeViewModel`. Navigate to it with the session's `Guid`.

- Resolve the view model before `InitializeComponent()`.
- Forward `OnNavigatedTo(e.Parameter)`, and call `ViewModel.Detach()` in `OnNavigatedFrom`.
- Handle `ExitRequested` with `Frame.GoBack()`.
- Handle `FinishDialogRequested` by showing the finish dialog, then call `ViewModel.CompleteFinishing()` if it closed with the primary button.

Ticking an ingredient in the cooking checklist is display state only and never affects what is deducted.

---

## Finish cooking: deduct from the pantry

**Finish cooking** is available on any step. It opens a dialog with one row per ingredient that has an amount: a checkbox ("I used this") and an editable amount. Unit is fixed. Rows start ticked at the recipe's amount; optional ingredients start unticked. Confirming calls:

```csharp
Task<CookingConsumptionResult> ApplyAsync(CookingConsumptionConfirmation confirmation, CancellationToken ct = default);

record CookingConsumptionConfirmation(Guid SessionId, Guid RecipeId, IReadOnlyList<ConsumptionEntry> Entries, DateTimeOffset ConfirmedAtUtc);
record ConsumptionEntry(int SequenceNumber, string IngredientName, MeasurementUnit Unit, decimal QuantityUsed);
```

Only entries to deduct are sent. Unticked rows and rows set to zero are left out. An empty list is valid.

**Rules**
- One transaction: all deductions and the `CookedMealLedger` row commit together, or nothing does.
- Ingredient names match exactly (trimmed, case-insensitive). Units are never converted: a row only matches stock in the same unit.
- Stock is taken soonest expiration first, no date last.
- Using more than the pantry holds takes everything there is and ignores the rest, without an error. A row that reaches zero stays in the table at zero and is never deleted.
- `SessionId` is the idempotency key. Applying it again with the same amounts returns `AlreadyApplied` and writes nothing. Applying it with different amounts returns `IdempotencyConflict`. A genuine second cook is a new session.
- The service never creates ingredient rows.

**`CookingConsumptionStatus`**

| Status | Meaning |
|---|---|
| `Applied` | Deductions committed. |
| `NothingToApply` | No entries. The ledger row is still written. |
| `AlreadyApplied` | Same session and amounts. Nothing written. |
| `IdempotencyConflict` | Same session, different amounts. Nothing written. |
| `ValidationFailed` | A bad request: empty IDs, duplicate or non-positive sequence number, blank or over-long name, unknown unit, quantity outside 0.001 to 1,000,000. |
| `Failed` | Storage error. Everything rolled back. |

`Deductions` lists what each entry did (`QuantityRequested` and `QuantityDeducted`, which can be less). `Issues` carries `INGREDIENT_NOT_FOUND` or `NO_MATCHING_STOCK` for entries that deducted nothing. These are for logs, not the screen. Exception text stays in the log.

---

## Registration

```csharp
// App.xaml.cs, ConfigureServices()
services.AddSingleton<ICookingSessionStore, CookingSessionStore>();
services.AddSingleton<ICookingStarter, CookingStarter>();
services.AddSingleton<ICookingNavigator, CookingNavigator>();
services.AddSingleton<IScreenAwakeService, ScreenAwakeService>();
services.AddSingleton<ICookingConsumptionService, CookingConsumptionService>();
services.AddTransient<CookingModeViewModel>();
services.AddTransient<FinishCookingViewModel>();   // injected into CookingModeViewModel

// App/Services/ViewRegistry.cs, RegisterViews()
navigation.Register<CookingModeViewModel, CookingModePage>();
```

---

## Limits

- One session at a time, and no persistence across app restarts.