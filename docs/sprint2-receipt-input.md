# REC-01-06 / UI-06: Receipt Upload

**Status:** implemented and running. OCR is a **temporary stub**, so scanning always reports a failed read until a real `IReceiptOcrProcessor` is registered.

---

## What the user gets

A **Receipts** item in the navigation sidebar opens the upload page, which provides:

- Title, short explanation, and three numbered steps (take a clear photo, drag it in or Browse, check the preview and press Scan).
- A drop zone that accepts drag-and-drop and highlights while a file is dragged over it.
- A **Browse** button (file picker) filtered to JPG, JPEG, PNG and WebP.
- A preview of the chosen image, plus file name, file size, **Replace** and **Remove**.
- A **Scan receipt** button, disabled until a valid file is chosen and while a scan is running. Scans check the file extension metadata.
- A **Cancel** button and progress ring while scanning.
- An error bar for rejected files and failed scans, and a status line for progress and results.

### Page states

| State | What shows |
|---|---|
| Empty | Instructions, drop zone with icon and Browse button, Scan disabled |
| Dragging over | Drop zone border highlighted |
| File chosen | Preview, file name and size, Replace and Remove, Scan enabled |
| Scanning | Progress ring, "Scanning receipt…", Cancel, Scan disabled |
| Result / error | Status text, or an error bar with a friendly message |

---

## Files added

| File | Project | Purpose |
|---|---|---|
| `Views/ReceiptUploadPage.xaml` | App | Layout, instructions, drop zone, preview, buttons, error bar |
| `Views/ReceiptUploadPage.xaml.cs` | App | WinUI-only plumbing: file picker, drag and drop, preview image, Remove |
| `Core/ViewModels/ReceiptUploadViewModel.cs` | Core | File validation, state, submit command, OCR handoff |
| `Core/Services/StubReceiptOcrProcessor.cs` | Core | **Temporary** placeholder OCR (see below) |

Tests (Core, xUnit):

| File | Purpose |
|---|---|
| `tests/ProjectPantry.Tests/ViewModels/ReceiptUploadViewModelTests.cs` | ViewModel tests using a fake OCR processor and temp files |
| `tests/ProjectPantry.Tests/ViewModels/FakeReceiptOcrProcessor.cs` | Test double for `IReceiptOcrProcessor` |

## Existing files changed

| File | Change |
|---|---|
| `App.xaml.cs` | Added `public static Window MainWindow`, assigned in `OnLaunched` (needed so the file picker can get a window handle). Registered `ReceiptUploadViewModel` as transient and `IReceiptOcrProcessor` to `StubReceiptOcrProcessor` as singleton. |
| `Views/ShellPage.xaml` | Added a **Receipts** `NavigationViewItem` (`Tag="Receipts"`) inside `NavigationView.MenuItems`. |
| `Views/ShellPage.xaml.cs` | One line mapping the `"Receipts"` tag to `ReceiptUploadViewModel`. |
| `Services/ViewRegistry.cs` | One line: `navigation.Register<ReceiptUploadViewModel, ReceiptUploadPage>();` |

---

## Architecture

Follows the repo split: anything needing `Microsoft.UI.*` is in App, everything else is in Core.

- **App (`ReceiptUploadPage`)** resolves its ViewModel with `App.GetService<ReceiptUploadViewModel>()` *before* `InitializeComponent()` (the sanctioned exception to the DI rules). It owns only the picker, drag events and the preview image.
- **Core (`ReceiptUploadViewModel`)** holds all logic, takes `IReceiptOcrProcessor` through its constructor, and is unit-tested with a fake.
- **Navigation** is by ViewModel type through `INavigationService`; the page is a flat one-line registration in `ViewRegistry`.

### ViewModel behavior

- **Accepted types:** `.jpg`, `.jpeg`, `.png`, `.webp` (case-insensitive), each mapped to its `image/*` content type.
- **Size limit:** 5 MB (an upload-level limit, not part of the engine-neutral OCR contract).
- **Rejections:** unsupported type, missing file, or over the limit each show a friendly message and clear the previous selection.
- **`ReceiptId`:** a new `Guid` is assigned when a file is accepted and reused if the same file is submitted again.
- **Stream ownership:** the ViewModel opens the file, passes it to OCR, and disposes it afterwards (`await using`). OCR must not keep it.
- **Only the file name is sent**, never the full path.
- **Cancellation:** Cancel stops the scan and shows "Scan cancelled." with no error.
- **Remove / Clear:** resets the selection, file info, error and status.

### Temp data storage (REC-05):

Save uploaded receipt images are stored in "$env:LOCALAPPDATA\ProjectPantry\receipts."

To view them in terminal, use 
```bash
explorer "$env:LOCALAPPDATA\ProjectPantry\receipts"
```

---

## OCR contract used (INT-01)

REC-01 consumes the merged Sprint 2 contracts in `ProjectPantry.Core.Models.Receipts` and `ProjectPantry.Core.Services`:

```csharp
Task<ReceiptOcrResult> IReceiptOcrProcessor.ExtractAsync(
    ReceiptImageInput image, CancellationToken cancellationToken = default);
```

Input is `ReceiptImageInput(ReceiptId, Content, ContentType, FileName)`.

The ticket sketch `{ "receiptImage": "receipt.jpg" }` is superseded by this contract. The original file name is carried in `FileName` for diagnostics, and the image itself is the `Content` stream. The contract wins over a ticket sketch, as CONTRIBUTING requires.

Before and after the OCR call the ViewModel checks:

1. `ReceiptContractValidation.ValidateImage(input)` on its own input.
2. The result's `ReceiptId` matches the input, and `ReceiptContractValidation.ValidateOcr(result)` passes. Otherwise the user sees "The scanner returned an unexpected result."

| OCR result | What the user sees |
|---|---|
| `Succeeded` | "Receipt scanned." |
| `PartiallySucceeded` | "Scanned, but some text may be missing." |
| `Failed` | "We couldn't read that receipt. Try a clearer, well-lit photo." |
| Contract violation | "The scanner returned an unexpected result. Please try again." |
| Exception | "Something went wrong while scanning." |

`ErrorCode`, `ErrorMessage`, exception text and file paths are never shown to the user.

---

## Temporary OCR stub

**No real implementation of `IReceiptOcrProcessor` exists yet.** The INT-01 *contract* is merged, but nothing implements it. A grep of the repo finds only the interface and the test fakes. Without a registration, `ValidateOnBuild` would crash the app at startup, because `ReceiptUploadViewModel` depends on it.

So `StubReceiptOcrProcessor` is registered in `ConfigureServices()`:

```csharp
services.AddSingleton<IReceiptOcrProcessor, StubReceiptOcrProcessor>();   // TEMP until a real IReceiptOcrProcessor is registered
```

It always returns a **valid `Failed` result** (`ErrorCode = "NOT_IMPLEMENTED"`), which passes `ValidateOcr`. In the app, pressing **Scan receipt** therefore shows "We couldn't read that receipt." That confirms the picker, validation, stream handling, OCR call and error handling all work end to end.

**Replacing the stub when real OCR lands:**

1. Delete `Core/Services/StubReceiptOcrProcessor.cs`.
2. Replace the stub registration in `App.xaml.cs` with the real implementation.
3. Don't leave both registrations, because the last one registered silently wins. If the OCR lane's PR also registers `IReceiptOcrProcessor`, resolve the `App.xaml.cs` merge conflict by keeping theirs, not both.

No ViewModel or page code changes.

---

## Tests

`ReceiptUploadViewModelTests` constructs the ViewModel directly with `FakeReceiptOcrProcessor`, using per-test temp files, and covers:

- File selection: valid types, unsupported types, missing file, size limit at and over the boundary, and a rejection clearing the previous selection.
- What OCR receives: content type mapping, file name only, contract-valid input, stream open during the call and disposed after.
- `ReceiptId` reuse for the same file and change for a different file.
- OCR outcomes: success, partial, failed (with no diagnostic leak), mismatched `ReceiptId`, empty text, and failed without error info.
- Cancellation and exceptions, with no exception text leaking to the user.

Run:

```powershell
dotnet build src\ProjectPantry.Core
dotnet test  tests\ProjectPantry.Tests
```

---

## Known limitations and open items

- **No handoff yet.** After a successful scan the ViewModel only shows a status. The contracts don't say who receives the `ReceiptOcrResult` or who calls `IReceiptIngredientParser` and `IRetailerIdentifier`.
- **5 MB limit** is the upload layer's choice. Tell the OCR lane.
- **Styling:** the page uses default WinUI styles and theme resources. Move to the shared `Styles/` dictionaries when UI-04 lands.
- **Remove during a scan** isn't blocked. Consider disabling Remove and Replace while `SubmitCommand.IsRunning`.
- **Home page entry point:** a "Scan a receipt" button on the dashboard is optional and belongs to the dashboard lane.

## Dependencies

- Blocks: review UI, and anything waiting on the receipt flow entry point.