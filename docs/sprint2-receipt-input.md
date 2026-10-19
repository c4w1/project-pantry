# Receipt Upload: REC-01 to REC-06 and UI-06

**Status:** implemented and running. Receipts are validated, previewed, **saved to local storage**, and handed to OCR. OCR itself is a **temporary stub**, so scanning always reports a failed read until a real `IReceiptOcrProcessor` is registered.

| Ticket | Scope | Delivered by |
|---|---|---|
| REC-01 | Primary page where users upload grocery receipts; clear instructions; entry point for receipt processing | `ReceiptUploadPage`, `ReceiptUploadViewModel`, **Receipts** nav item |
| REC-02 | File picker for local files; JPG, JPEG and PNG supported | `Browse_Click` (`FileOpenPicker`), filtered to `AllowedExtensions` (WebP also accepted) |
| REC-03 | Drag-and-drop upload; dropped files populate the preview | Page-level drop target (`Page_Drop` and related handlers) |
| REC-04 | Validate image formats; error for unsupported files | Extension check plus file-signature check in `SetReceiptFile` |
| REC-05 | Store uploaded receipts locally for later review or reprocessing | `IReceiptStorageService` / `ReceiptStorageService` |
| REC-06 | Preview the uploaded image before OCR so the user can confirm it | `Preview` image in the drop zone, with Replace, Remove and an explicit Scan |
| UI-06 | Complete upload and submit interface | `ReceiptUploadPage.xaml` and its states |

These tickets overlap heavily, so they share the same files below.

---

## What the user gets

A **Receipts** item in the navigation sidebar opens the upload page, which provides:

- Title, short explanation, and three numbered steps (take a clear photo, drag it in or Browse, check the preview and press Scan).
- A **drop zone**. A receipt image can be dropped **anywhere on the page**, and the box highlights while a file is dragged over.
- A **Browse** button (file picker) that opens in the Pictures folder with thumbnails, filtered to JPG, JPEG, PNG and WebP.
- A **preview** of the chosen image, with file name, file size, **Replace** and **Remove**.
- A **Scan receipt** button, disabled until a valid file is chosen and while a scan runs. **Nothing is processed until the user presses it**, which is the confirmation step REC-06 asks for.
- A **Cancel** button and progress ring while scanning.
- An error bar for rejected files and failed scans, and a status line for progress and results.

### Page states

| State | What shows |
|---|---|
| Empty | Instructions, drop zone with icon and Browse button, Scan disabled |
| Dragging over | Drop zone border highlighted (file drags only; text or links show "not allowed") |
| File chosen | Preview, file name and size, Replace and Remove, Scan enabled |
| Saving / scanning | Progress ring, "Saving receipt…" then "Scanning receipt…", Cancel, Scan disabled, drops refused |
| Result / error | Status text, or an error bar with a friendly message |

---

## Files added

| File | Project | Purpose |
|---|---|---|
| `Views/ReceiptUploadPage.xaml` | App | Layout, instructions, drop zone, preview, buttons, error bar |
| `Views/ReceiptUploadPage.xaml.cs` | App | WinUI-only plumbing: file picker, drag and drop, preview image, Remove |
| `Core/ViewModels/ReceiptUploadViewModel.cs` | Core | Validation, state, storage and OCR handoff |
| `Core/Helpers/ImageSignature.cs` | Core | Identifies JPEG, PNG and WebP from a file's first bytes (REC-04) |
| `Core/Services/IReceiptStorageService.cs` | Core | Storage interface and `StoredReceipt` record (REC-05) |
| `Core/Services/ReceiptStorageService.cs` | Core | Saves, finds, opens and deletes stored receipts (REC-05) |
| `Core/Services/StubReceiptOcrProcessor.cs` | Core | **Temporary** placeholder OCR (see below) |

Tests (Core, xUnit):

| File | Purpose |
|---|---|
| `tests/ProjectPantry.Tests/ViewModels/ReceiptUploadViewModelTests.cs` | ViewModel tests using a fake OCR processor, the real storage service and temp folders |
| `tests/ProjectPantry.Tests/ViewModels/FakeReceiptOcrProcessor.cs` | Test double for `IReceiptOcrProcessor` |
| `tests/ProjectPantry.Tests/Services/ReceiptStorageServiceTests.cs` | Storage service tests against a temp folder |

## Existing files changed

| File | Change |
|---|---|
| `App.xaml.cs` | Added `public static Window MainWindow`, assigned in `OnLaunched` (the file picker needs a window handle). Registered `ReceiptUploadViewModel` (transient), `IReceiptOcrProcessor` to `StubReceiptOcrProcessor` (singleton) and `IReceiptStorageService` to `ReceiptStorageService` (singleton). |
| `Views/ShellPage.xaml` | Added a **Receipts** `NavigationViewItem` (`Tag="Receipts"`) inside `NavigationView.MenuItems`. |
| `Views/ShellPage.xaml.cs` | One line mapping the `"Receipts"` tag to `ReceiptUploadViewModel`. |
| `Services/ViewRegistry.cs` | One line: `navigation.Register<ReceiptUploadViewModel, ReceiptUploadPage>();` |

---

## Architecture

Follows the repo split: anything needing `Microsoft.UI.*` is in App, everything else is in Core.

- **App (`ReceiptUploadPage`)** resolves its ViewModel with `App.GetService<ReceiptUploadViewModel>()` *before* `InitializeComponent()` (the sanctioned exception to the DI rules). It owns only the picker, the drag events and the preview image.
- **Core (`ReceiptUploadViewModel`)** holds all logic. It takes `IReceiptOcrProcessor` and `IReceiptStorageService` through its constructor and is unit-tested with a fake OCR processor and a temp-folder storage service.
- **Navigation** is by ViewModel type through `INavigationService`; the page is a flat one-line registration in `ViewRegistry`.

### Receipt flow

1. **Select** (Browse or drop). `SetReceiptFile` validates the file, assigns a new `ReceiptId`, and the page shows the preview.
2. **Confirm.** The user checks the preview and can Replace or Remove. Nothing is saved or processed yet.
3. **Scan receipt.** The ViewModel copies the file into local storage (REC-05), opens the **stored copy**, validates it against the INT-01 contract, and calls OCR.
4. **Result.** The status or error is shown. The stored copy is kept either way.

### ViewModel behavior

- **Validation (REC-04), in order:** extension is `.jpg`, `.jpeg`, `.png` or `.webp` (case-insensitive); file exists; size is at most 5 MB; **the file's first bytes match a real JPEG, PNG or WebP**. A text file renamed to `.jpg`, or an empty file, is rejected with "That file isn't a valid JPG, PNG, or WebP image."
- **Content type comes from the bytes, not the extension**, so a PNG saved as `.jpg` reaches OCR labeled `image/png`.
- **Rejections** show a friendly message and clear the previous selection, so a stale preview can't remain.
- **`ReceiptId`:** a new `Guid` is assigned when a file is accepted and reused if the same file is submitted again.
- **Stream ownership:** the ViewModel opens the stored copy, passes it to OCR and disposes it afterwards (`await using`). OCR must not keep it.
- **Only the file name is sent** to OCR, never a path.
- **Save failure:** if the copy can't be written (disk full, permissions), the user sees "We couldn't save a copy of that receipt. Check your disk space and try again." and OCR is not called.
- **Cancellation:** Cancel stops the scan and shows "Scan cancelled." with no error.
- **Remove / `Clear()`:** resets the selection, file name, file size, error and status. The bindable `HasFile` and `IsEmpty` flags drive which parts of the page are visible.
- **Drops while a scan is running are refused**, so the file can't change underneath an active scan.

---

## Local receipt storage (REC-05)

Receipts are saved to:

```
%LOCALAPPDATA%\ProjectPantry\receipts\{ReceiptId}.jpg | .png | .webp
```

- **Named by `ReceiptId` only**, never by the user's file name, so there is no path-traversal risk and the ID is the key for later review and reprocessing.
- **Written atomically.** The copy goes to a `.tmp` name and is renamed on success, so a crash or cancellation never leaves a half-written image that looks real.
- **Saving the same ID again replaces the copy**, so retries are safe.
- **The folder is created on the first save.** The service constructor does no I/O, as the DI rules require (`ValidateOnBuild` constructs the graph at startup).
- **The original file is never modified or moved.**
- **Kept after failures.** The stored copy stays when OCR fails or is cancelled, since those are the receipts most likely to be reprocessed.

`IReceiptStorageService` offers `SaveAsync`, `Find(receiptId)`, `OpenRead(receipt)` and `Delete(receiptId)`. Later lanes can reprocess a receipt by finding it by `ReceiptId` and passing the stream to `IReceiptOcrProcessor`.

**Checking it by hand:** run the app, pick an image, press **Scan receipt** (it will report a failed read because of the stub), then open `%LOCALAPPDATA%\ProjectPantry\receipts`. One file named after the receipt's ID should appear, and opening it shows the picked image.

---

## OCR contract used (INT-01)

The page consumes the merged Sprint 2 contracts in `ProjectPantry.Core.Models.Receipts` and `ProjectPantry.Core.Services`:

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

**No real implementation of `IReceiptOcrProcessor` exists yet.** The INT-01 *contract* is merged, but nothing implements it. A search of the repo finds only the interface and the test fakes. Without a registration, `ValidateOnBuild` would crash the app at startup, because `ReceiptUploadViewModel` depends on it.

So `StubReceiptOcrProcessor` is registered in `ConfigureServices()`:

```csharp
services.AddSingleton<IReceiptOcrProcessor, StubReceiptOcrProcessor>();   // TEMP until a real IReceiptOcrProcessor is registered
```

It always returns a **valid `Failed` result** (`ErrorCode = "NOT_IMPLEMENTED"`), which passes `ValidateOcr`. In the app, pressing **Scan receipt** therefore shows "We couldn't read that receipt." That confirms the picker, validation, storage, stream handling, OCR call and error handling all work end to end. Implementing OCR is outside these tickets.

**Replacing the stub when real OCR lands:**

1. Delete `Core/Services/StubReceiptOcrProcessor.cs`.
2. Replace the stub registration in `App.xaml.cs` with the real implementation.
3. Don't leave both registrations, because the last one registered silently wins. If the OCR lane's PR also registers `IReceiptOcrProcessor`, resolve the `App.xaml.cs` merge conflict by keeping theirs, not both.

No ViewModel or page code changes.

---

## Tests

`ReceiptUploadViewModelTests` constructs the ViewModel directly with `FakeReceiptOcrProcessor` and a `ReceiptStorageService` rooted in a per-test temp folder (never the real `%LOCALAPPDATA%` folder). It covers:

- **Selection and validation:** valid types, unsupported types, missing file, size limit at and over the boundary, a text file renamed to `.jpg`, an empty file, and a rejection clearing the previous selection and error.
- **UI-06 state:** `HasFile`, `IsEmpty` and `FileSizeText` for the initial, accepted, replaced and rejected cases, their `PropertyChanged` notifications, and `Clear()` (resets everything, disables Scan, clears the error and status, works on an empty ViewModel, and lets the same file be picked again with a new `ReceiptId`).
- **What OCR receives:** content type from the file's bytes (including a PNG saved as `.jpg`), file name only, contract-valid input, and a stream that is readable during the call and disposed after.
- **Storage:** a copy is saved under the `ReceiptId`, kept when OCR fails, and a storage failure shows the save error without calling OCR.
- **`ReceiptId`:** reused for the same file, changed for a different file.
- **OCR outcomes:** success, partial, failed (with no diagnostic leak), mismatched `ReceiptId`, empty text, and failed without error info.
- **Cancellation and exceptions,** with no exception text leaking to the user.

`ReceiptStorageServiceTests` covers copying under the ID, folder creation on first use, keeping the original, replacing on a repeated save, no leftover temp files, missing source, cancellation, unsupported content type, empty ID, `Find`, `OpenRead` and `Delete`.

Run:

```powershell
dotnet build src\ProjectPantry.Core
dotnet test  tests\ProjectPantry.Tests
```

### Manual checks (the picker and drop need the running app)

1. **REC-02:** Browse opens in Pictures with thumbnails; `.jpg`, `.jpeg` and `.png` each load a preview.
2. **REC-03:** dragging an image onto empty space outside the box fills the preview; dragging selected text shows "not allowed".
3. **REC-04:** a `.txt` renamed to `.jpg`, and a `.gif`, each show an error and no preview.
4. **REC-05:** after Scan, the image appears in `%LOCALAPPDATA%\ProjectPantry\receipts`.
5. **REC-06:** the preview shows before Scan; Replace and Remove work; nothing is processed until Scan is pressed.

---

## Known limitations and open items

- **No handoff yet.** After a successful scan the ViewModel only shows a status. The contracts don't say who receives the `ReceiptOcrResult` or who calls `IReceiptIngredientParser` and `IRetailerIdentifier`. Agree with the review-UI / INT-02 owners (for example `NavigateTo<ReceiptReviewViewModel>(result)`), then add the call at the `// Handoff` comment in `SubmitAsync`.
- **No database record of stored receipts.** The purchase-history and import-ledger schema belongs to the Sprint 2 migration owner. Files are keyed by `ReceiptId`, so that table can reference them without changes here.
- **No cleanup or retention policy.** Stored images are never deleted automatically, and picking a new file after a scan leaves the earlier copy on disk. `IReceiptStorageService.Delete` exists for whoever builds a "remove receipt" feature or a retention rule.
- **Privacy.** Receipts can show names and partial card numbers, and the stored images are plain files in the user's profile, like the database. Don't log stored paths or image contents.
- **Validation checks the format, not decodability.** A corrupted image with a valid header passes. An optional `ImageFailed` handler on the preview could clear the selection and show an error.
- **Original file name** isn't carried on `ReceiptOcrResult`. If review or history needs it, raise it with those lanes.
- **5 MB limit** is the upload layer's choice, not part of the engine-neutral OCR contract. Tell the OCR lane.
- **Styling:** the page uses default WinUI styles and theme resources. Move to the shared `Styles/` dictionaries when UI-04 lands.
- **Remove and Replace aren't blocked during a scan** (drops are). Consider disabling both while `SubmitCommand.IsRunning`.
- **Home page entry point:** a "Scan a receipt" button on the dashboard is optional and belongs to the dashboard lane.
- **Drops are page-wide only.** A file dropped on the sidebar or another page isn't handled; supporting that would put drop handlers on `ShellPage` and pass the path through `INavigationAware`.

## Dependencies

- **Depends on:** APP-07 (navigation) and the INT-01 contracts (`IReceiptOcrProcessor`, `ReceiptImageInput`, `ReceiptOcrResult`, `ReceiptContractValidation`).
- **Blocks:** the review UI and anything waiting on the receipt flow entry point or on stored receipts for reprocessing.