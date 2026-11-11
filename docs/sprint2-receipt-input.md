# Receipt Upload and Logging: REC-01 to REC-06, UI-06 and APP-06

**Status:** implemented and running.
- **Receipt upload:** receipts are validated, previewed, **saved to local storage**, and handed to OCR.
- **Logging (APP-06):** the app writes a rolling log file under `%LOCALAPPDATA%\ProjectPantry\logs`, and any class can log by injecting `ILogger<T>`.
- **OCR:** a temporary stub stood in until a real `IReceiptOcrProcessor` was registered (see "Temporary OCR stub").

| Ticket | Scope | Delivered by |
|---|---|---|
| REC-01 | Primary page where users upload grocery receipts; clear instructions; entry point for receipt processing | `ReceiptUploadPage`, `ReceiptUploadViewModel`, **Receipts** nav item |
| REC-02 | File picker for local files; JPG, JPEG and PNG supported | `Browse_Click` (`FileOpenPicker`), filtered to `AllowedExtensions` (WebP, HEIC and HEIF also accepted) |
| REC-03 | Drag-and-drop upload; dropped files populate the preview | Page-level drop target (`Page_Drop` and related handlers) |
| REC-04 | Validate image formats; error for unsupported files | Extension check plus file-signature check in `SetReceiptFile` |
| REC-05 | Store uploaded receipts locally for later review or reprocessing | `IReceiptStorageService` / `ReceiptStorageService` |
| REC-06 | Preview the uploaded image before OCR so the user can confirm it | `Preview` image in the drop zone, with Replace, Remove and an explicit Scan |
| UI-06 | Complete upload and submit interface | `ReceiptUploadPage.xaml` and its states |
| APP-06 | Add logging framework | `LoggingConfiguration.AddPantryLogging()`, `ILogger<T>` injection, global exception logging |

The REC tickets and UI-06 overlap heavily, so they share the same files below. APP-06 is separate and is described in its own section.

---

## What the user gets

A **Receipts** item in the navigation sidebar opens the upload page, which provides:

- Title, short explanation, and three numbered steps (take a clear photo, drag it in or Browse, check the preview and press Scan).
- A **drop zone**. A receipt image can be dropped **anywhere on the page**, and the box highlights while a file is dragged over.
- A **Browse** button (file picker) that opens in the Pictures folder with thumbnails, filtered to JPG, JPEG, PNG, WebP, HEIC and HEIF.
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
| Preparing / saving / scanning | Progress ring, "Preparing image…", "Saving receipt…" then "Scanning receipt…", Cancel, Scan disabled, drops refused |
| Result / error | Status text, or an error bar with a friendly message |

---

## Files added

| File | Project | Purpose |
|---|---|---|
| `Views/ReceiptUploadPage.xaml` | App | Layout, instructions, drop zone, preview, buttons, error bar |
| `Views/ReceiptUploadPage.xaml.cs` | App | WinUI-only plumbing: file picker, drag and drop, preview image, Remove |
| `Core/ViewModels/ReceiptUploadViewModel.cs` | Core | Validation, state, storage, OCR handoff and logging |
| `Core/Helpers/ImageSignature.cs` | Core | Identifies JPEG, PNG, WebP and HEIC/HEIF from a file's first bytes (REC-04) |
| `Core/Services/IReceiptImagePreparer.cs` | Core | Interface for converting HEIC and shrinking oversized photos, and the `PreparedReceiptImage` record |
| `App/Services/WindowsReceiptImagePreparer.cs` | App | Implements it with `Windows.Graphics.Imaging`, which is why it lives in App |
| `Core/Services/IReceiptStorageService.cs` | Core | Storage interface and `StoredReceipt` record (REC-05) |
| `Core/Services/ReceiptStorageService.cs` | Core | Saves, finds, opens and deletes stored receipts (REC-05) |
| `Core/Services/StubReceiptOcrProcessor.cs` | Core | **Temporary** placeholder OCR (see below) |
| `Core/Helpers/LoggingConfiguration.cs` | Core | `AddPantryLogging()`: logging setup, the only file that references Serilog (APP-06) |

Tests (Core, xUnit):

| File | Purpose |
|---|---|
| `tests/ProjectPantry.Tests/ViewModels/ReceiptUploadViewModelTests.cs` | ViewModel tests using a fake OCR processor, the real storage service, `NullLogger` and temp folders |
| `tests/ProjectPantry.Tests/ViewModels/FakeReceiptOcrProcessor.cs` | Test double for `IReceiptOcrProcessor` |
| `tests/ProjectPantry.Tests/ViewModels/FakeReceiptImagePreparer.cs` | Test double for `IReceiptImagePreparer` |
| `tests/ProjectPantry.Tests/Helpers/ImageSignatureTests.cs` | File-signature tests, including the HEIC and HEIF brands |
| `tests/ProjectPantry.Tests/Services/ReceiptStorageServiceTests.cs` | Storage service tests against a temp folder |
| `tests/ProjectPantry.Tests/Helpers/LoggingConfigurationTests.cs` | Logging setup tests against a temp folder (APP-06) |

## Existing files changed

| File | Change |
|---|---|
| `App.xaml.cs` | Added `public static Window MainWindow`, assigned in `OnLaunched` (the file picker needs a window handle). Registered `ReceiptUploadViewModel` (transient), `IReceiptOcrProcessor` (singleton) and `IReceiptStorageService` to `ReceiptStorageService` (singleton). **APP-06:** `services.AddPantryLogging()` as the first line of `ConfigureServices()`, global exception logging registered after the container is built, a "Project Pantry starting" log line, and database-initialization failures in `OnLaunched` now logged instead of written to `Debug.WriteLine`. |
| `Views/ShellPage.xaml` | Added a **Receipts** `NavigationViewItem` (`Tag="Receipts"`) inside `NavigationView.MenuItems`. |
| `Views/ShellPage.xaml.cs` | One line mapping the `"Receipts"` tag to `ReceiptUploadViewModel`. |
| `Services/ViewRegistry.cs` | One line: `navigation.Register<ReceiptUploadViewModel, ReceiptUploadPage>();` |
| `ProjectPantry.Core.csproj` | **APP-06:** added packages `Serilog.Extensions.Logging`, `Serilog.Sinks.File` and `Serilog.Sinks.Debug`. |

---

## Architecture

Follows the repo split: anything needing `Microsoft.UI.*` is in App, everything else is in Core.

- **App (`ReceiptUploadPage`)** resolves its ViewModel with `App.GetService<ReceiptUploadViewModel>()` *before* `InitializeComponent()` (the sanctioned exception to the DI rules). It owns only the picker, the drag events and the preview image.
- **Core (`ReceiptUploadViewModel`)** holds all logic. It takes `IReceiptOcrProcessor`, `IReceiptStorageService` and `ILogger<ReceiptUploadViewModel>` through its constructor and is unit-tested with a fake OCR processor, a temp-folder storage service and `NullLogger`.
- **Navigation** is by ViewModel type through `INavigationService`; the page is a flat one-line registration in `ViewRegistry`.

### Receipt flow

1. **Select** (Browse or drop). `SetReceiptFile` validates the file, assigns a new `ReceiptId`, and the page shows the preview.
2. **Confirm.** The user checks the preview and can Replace or Remove. Nothing is saved or processed yet.
3. **Scan receipt.** The ViewModel prepares the image (see "Large photos and HEIC"), saves the result into local storage (REC-05), opens the **stored copy**, validates it against the INT-01 contract, and calls OCR. The outcome is logged.
4. **Result.** The status or error is shown. The stored copy is kept only when the scan produced something to review.

### ViewModel behavior

- **Validation (REC-04), in order:** extension is `.jpg`, `.jpeg`, `.png`, `.webp`, `.heic` or `.heif` (case-insensitive); file exists; size is at most 20 MB; **the file's first bytes match a real JPEG, PNG, WebP or HEIC/HEIF**; a HEIC/HEIF file also needs a decoder on this PC. A text file renamed to `.jpg`, or an empty file, is rejected with "That file isn't a valid JPG, PNG, WebP, or HEIC image."
- **Content type comes from the bytes, not the extension**, so a PNG saved as `.jpg` reaches OCR labeled `image/png`.
- **Rejections** show a friendly message and clear the previous selection, so a stale preview can't remain.
- **`ReceiptId`:** a new `Guid` is assigned when a file is accepted and reused if the same file is submitted again.
- **Stream ownership:** the ViewModel opens the stored copy, passes it to OCR and disposes it afterwards (`await using`). OCR must not keep it.
- **Only the file name is sent** to OCR, never a path.
- **Save failure:** if the copy can't be written (disk full, permissions), the user sees "We couldn't save a copy of that receipt. Check your disk space and try again." and OCR is not called.
- **Cancellation:** Cancel stops the scan and shows "Scan cancelled." with no error.
- **Remove / `Clear()`:** resets the selection, file name, file size, scan, error and status. The bindable `HasFile` and `IsEmpty` flags drive which parts of the page are visible.
- **Remove and Replace during a scan** stop it. The abandoned scan can't report back over the file that replaced it.
- **Drops while a scan is running are refused**, so the file can't change underneath an active scan.

---

## Large photos and HEIC

Before anything is saved, `IReceiptImagePreparer.PrepareAsync` gets the image ready for OCR:

| Image | Result |
|---|---|
| JPG, PNG or WebP with a long edge of 3000 pixels or less | Used as it is |
| JPG longer than that | Shrunk to 3000 pixels and kept as JPG |
| PNG or WebP longer than that | Shrunk to 3000 pixels and written as PNG |
| HEIC or HEIF | Written as PNG, shrunk as well if longer than 3000 pixels |

- **The stored copy is the prepared image,** so `{ReceiptId}.png` can be the copy of a HEIC photo. The file the user picked is never changed.
- **EXIF rotation is applied** when an image is rewritten, so the output is upright. An image that isn't rewritten keeps its rotation flag, as it did before this change.
- **HEIC needs two optional Windows extensions,** the HEIF decoder and the HEVC codec, and `BitmapDecoder` only tells us about the first. With no HEIF decoder the file is refused at selection. If the conversion fails at scan time the user gets the same message: "This PC can't read that HEIC photo. Export it as a JPG and try again."
- **Any other preparation failure isn't fatal.** Windows only reads WebP with an optional extension, while Tesseract has its own decoders, so a warning is logged and the original image is scanned.

`BitmapTransform` scales the image as stored and EXIF rotation comes afterwards, so the scaled size in `WindowsReceiptImagePreparer` is in stored terms and is swapped for the encoder when the photo is on its side. Getting this wrong doesn't throw, it writes a sheared picture. Core tests can't load this class, because it needs `Windows.*`, so check a rotated phone photo by hand after changing it.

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
- **Deleted when the scan comes to nothing.** The stored copy is deleted when OCR fails, the scan is cancelled, or the user removes or replaces the receipt before sending it to classification. There is no retention rule beyond that.
- **Kept once it goes to classification.** From then on the receipt may have been imported and purchase history refers to it by `ReceiptId`, so the upload page no longer deletes it. A receipt that is classified but never imported keeps its copy.

`IReceiptStorageService` offers `SaveAsync`, `Find(receiptId)`, `OpenRead(receipt)` and `Delete(receiptId)`. Later lanes can reprocess a receipt by finding it by `ReceiptId` and passing the stream to `IReceiptOcrProcessor`.

**Checking it by hand:** run the app, pick an image, press **Scan receipt**, then open `%LOCALAPPDATA%\ProjectPantry\receipts`. One file named after the receipt's ID should appear, and opening it shows the picked image.

---

## Logging (APP-06)

### What was added

- **Framework:** `Microsoft.Extensions.Logging` is the abstraction every class uses. **Serilog** provides the file and debugger output, and only `Core/Helpers/LoggingConfiguration.cs` references it, so swapping the backend later means changing that one file.
- **Registration:** one line, the first in `ConfigureServices()`:

  ```csharp
  services.AddPantryLogging();
  ```

- **Usage:** inject `ILogger<T>` through the constructor, like any other dependency. Core only needs the logging abstractions, so it still builds on Linux and in the Docker CI check.

### Where logs go

```
%LOCALAPPDATA%\ProjectPantry\logs\pantry-YYYYMMDD.log
```

- A new file each day, **14 days kept**, and a file also rolls at **10 MB**.
- Lines are written immediately (not buffered), so the last lines survive a crash.
- Several app instances can write to the same folder.
- The debugger's **Output** window receives the same lines during development.
- Open the folder with `explorer "$env:LOCALAPPDATA\ProjectPantry\logs"`.

### Format and levels

```
2026-10-19 03:50:47.708 -04:00 [INF] ProjectPantry.App.App: Project Pantry starting
2026-10-19 03:51:03.400 -04:00 [WRN] ProjectPantry.Core.ViewModels.ReceiptUploadViewModel: OCR failed for receipt "<ReceiptId>": <ErrorCode> <message>
```

Each line has a timestamp with UTC offset, a level, the class that logged it, the message and, if present, the exception with its stack trace.

- The default minimum level is **Information**. Debug lines are not written unless the level is lowered (`AddPantryLogging(minimumLevel: LogEventLevel.Debug)`).
- Categories starting with `Microsoft` (EF Core and others) are held at **Warning**, because EF Core logs every SQL command at Information and would drown the file.

### Logging must never stop the app

If the log folder can't be created (permissions, a file in the way), `AddPantryLogging` falls back to debugger-only output and writes a warning there, instead of throwing during startup. The DI graph is built in the `App` constructor, where an exception would kill the app with no window.

### Unhandled errors

`App.xaml.cs` records three kinds of failure at Critical or Error level. None of the handlers marks the error as handled, so crash behavior is unchanged and they only record what happened:

- unhandled UI exceptions (`Application.UnhandledException`);
- unhandled exceptions anywhere in the process (`AppDomain.CurrentDomain.UnhandledException`);
- unobserved task exceptions (`TaskScheduler.UnobservedTaskException`).

WinUI "stowed exceptions" (an exception thrown inside a `Page` constructor during navigation) may still produce no log line, as CONTRIBUTING describes. Debugging in Visual Studio with CLR exceptions enabled remains the tool for those.

Database initialization failures in `OnLaunched` are logged at Critical, and the user gets a dialog offering Retry and Quit (`DatabaseStartup`).

### What `ReceiptUploadViewModel` logs

| Event | Level | Contents |
|---|---|---|
| Copy to local storage failed | Error | Exception, `ReceiptId` |
| Image or OCR result broke the INT-01 contract | Error | `ReceiptId`, validation errors |
| OCR returned `Failed` | Warning | `ReceiptId`, `ErrorCode`, `ErrorMessage` |
| Scan finished | Information | `ReceiptId`, OCR status, line count |
| Scan cancelled | Information | `ReceiptId` |
| Unexpected exception while scanning | Error | Exception, `ReceiptId` |
| File selected, saved or rejected | Debug | `ReceiptId`, content type, size, rejection reason |

The `ErrorCode` the user never sees is recorded here, so a failed scan can be diagnosed from the log even though the screen only shows a friendly message.

### Rules for everyone (to add to CONTRIBUTING.md)

- Inject `ILogger<T>`. Don't use `Debug.WriteLine`, `Console.WriteLine` or a static logger.
- Use **message templates** with named placeholders (`"Receipt {ReceiptId} failed"`), not string interpolation. Pass the exception as the first argument: `LogError(ex, "...")`.
- Levels: **Debug** = developer detail; **Information** = normal milestones; **Warning** = recoverable or unexpected-but-handled; **Error** = an operation failed; **Critical** = the app can't continue.
- **Never log** API keys, image bytes, receipt text, or full file paths. Log IDs (`ReceiptId`, `EntryId`) instead. This follows the Sprint 2 contracts, which forbid secrets and image bytes in error logs.
- Tests pass `NullLogger<T>.Instance`.

### Checking it by hand

Run the app, scan a receipt, and open the logs folder. The file should contain the startup line and one line for the scan result.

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
| `Succeeded` | "Receipt scanned. Review or edit the extracted text below." |
| `PartiallySucceeded` | "Review the highlighted lines before continuing." |
| `Failed` with `ENGINE_UNAVAILABLE` | "The receipt scanner is unavailable. Please try again after restarting the app." |
| `Failed` (any other code) | "We couldn't read that receipt. Try a clearer, well-lit photo." |
| Contract violation | "The scanner returned an unexpected result. Please try again." |
| Exception | "Something went wrong while scanning." |

`ErrorCode`, `ErrorMessage`, exception text and file paths are never shown to the user. They are written to the log instead.

A result's `ReviewNote` shows in a warning bar above the review, whatever the status. With "Read receipts with AI" on in Settings, the registered `IReceiptOcrProcessor` sends the photo to Claude Haiku 5.5 and falls back to Tesseract with a note: see `docs/sprint3/ai-receipt-reader.md`. Its lines show "Read by AI" and aren't highlighted, so a `PartiallySucceeded` result from it, whose prices don't add up, shows the note and the `Succeeded` text.

---

## Temporary OCR stub

The INT-01 *contract* was merged before any implementation of it. To keep the page working end to end, `StubReceiptOcrProcessor` was registered in `ConfigureServices()`. Without a registration, `ValidateOnBuild` would crash the app at startup, because `ReceiptUploadViewModel` depends on it.

```csharp
services.AddSingleton<IReceiptOcrProcessor, StubReceiptOcrProcessor>();   // TEMP until a real IReceiptOcrProcessor is registered
```

It always returns a **valid `Failed` result** (`ErrorCode = "NOT_IMPLEMENTED"`), which passes `ValidateOcr`, so pressing **Scan receipt** exercises the picker, validation, storage, stream handling, OCR call and error handling without a real engine. Implementing OCR is outside these tickets.

**When a real implementation is registered:**

1. Delete `Core/Services/StubReceiptOcrProcessor.cs`.
2. Make sure only the real implementation is registered in `App.xaml.cs`. If both are present, the last one registered silently wins. If the OCR lane's PR also registers `IReceiptOcrProcessor`, resolve the `App.xaml.cs` merge conflict by keeping theirs, not both.

No ViewModel or page code changes.

---

## Tests

`ReceiptUploadViewModelTests` constructs the ViewModel directly with `FakeReceiptOcrProcessor`, a `ReceiptStorageService` rooted in a per-test temp folder (never the real `%LOCALAPPDATA%` folder) and `NullLogger`. It covers:

- **Selection and validation:** valid types, HEIC with and without a decoder, unsupported types, missing file, size limit at and over the boundary, a text file renamed to `.jpg`, an empty file, and a rejection clearing the previous selection and error.
- **UI-06 state:** `HasFile`, `IsEmpty` and `FileSizeText` for the initial, accepted, replaced and rejected cases, their `PropertyChanged` notifications, and `Clear()` (resets everything, disables Scan, clears the error and status, works on an empty ViewModel, and lets the same file be picked again with a new `ReceiptId`).
- **What OCR receives:** content type from the file's bytes (including a PNG saved as `.jpg`), file name only, contract-valid input, and a stream that is readable during the call and disposed after.
- **Preparation:** OCR reads the prepared image, temporary files are removed, a failed HEIC conversion stops the scan with the export message, and any other failure scans the original.
- **Storage:** a copy is saved under the `ReceiptId`; it is deleted when OCR fails, the scan is cancelled or the receipt is removed or replaced, and kept once the receipt goes to classification. A storage failure shows the save error without calling OCR.
- **`ReceiptId`:** reused for the same file, changed for a different file.
- **OCR outcomes:** success, partial, failed (with no diagnostic leak), mismatched `ReceiptId`, empty text, and failed without error info.
- **Cancellation and exceptions,** with no exception text leaking to the user.

`ReceiptStorageServiceTests` covers copying under the ID, folder creation on first use, keeping the original, replacing on a repeated save, no leftover temp files, missing source, cancellation, unsupported content type, empty ID, `Find`, `OpenRead` and `Delete`.

`LoggingConfigurationTests` (APP-06) writes to a temp folder and covers: the default folder location, folder creation and the written level, category and message, typed `ILogger<T>` resolution, Debug suppressed by default but written when the level is lowered, `Microsoft` categories held at Warning, exception type and message written, and the fallback when the log folder can't be created (no exception, logging still works).

Run:

```powershell
dotnet build src\ProjectPantry.Core
dotnet test  tests\ProjectPantry.Tests
```

### Manual checks (the picker, drop and log file need the running app)

1. **REC-02:** Browse opens in Pictures with thumbnails; `.jpg`, `.jpeg` and `.png` each load a preview.
2. **REC-03:** dragging an image onto empty space outside the box fills the preview; dragging selected text shows "not allowed".
3. **REC-04:** a `.txt` renamed to `.jpg`, and a `.gif`, each show an error and no preview.
4. **REC-05:** after Scan, the image appears in `%LOCALAPPDATA%\ProjectPantry\receipts`.
5. **REC-06:** the preview shows before Scan; Replace and Remove work; nothing is processed until Scan is pressed.
6. **APP-06:** after launching and scanning, `%LOCALAPPDATA%\ProjectPantry\logs\pantry-YYYYMMDD.log` exists and contains the startup line and a line for the scan result, with no file paths or receipt text.

---

## Known limitations and open items

- **No handoff yet.** After a successful scan the ViewModel only shows a status. The contracts don't say who receives the `ReceiptOcrResult` or who calls `IReceiptIngredientParser` and `IRetailerIdentifier`. Agree with the review-UI / INT-02 owners (for example `NavigateTo<ReceiptReviewViewModel>(result)`), then add the call at the `// Handoff` comment in `SubmitAsync`.
- **No database record of stored receipts.** The purchase-history and import-ledger schema belongs to the Sprint 2 migration owner. Files are keyed by `ReceiptId`, so that table can reference them without changes here.
- **No cleanup or retention policy for stored receipts.** Stored images are never deleted automatically, and picking a new file after a scan leaves the earlier copy on disk. `IReceiptStorageService.Delete` exists for whoever builds a "remove receipt" feature or a retention rule.
- **Privacy.** Receipts can show names and partial card numbers, and the stored images are plain files in the user's profile, like the database. With "Read receipts with AI" on, the photo is also sent to Anthropic.
- **Logs are local only.** Log lines never contain receipt text, image bytes or paths, but exception messages written by the framework can include file paths. If a "send logs" feature is ever added, it needs its own privacy review. There is no in-app log viewer.
- **Serilog choice.** APP-06 uses Serilog behind `Microsoft.Extensions.Logging`. The team should confirm it is acceptable; replacing it only means changing `LoggingConfiguration.cs`.
- **Logging adoption is per lane.** Only `ReceiptUploadViewModel` and `App.xaml.cs` log so far. Other ViewModels and services should adopt `ILogger<T>` as they are touched.
- **Validation checks the format, not decodability.** A corrupted image with a valid header passes. An optional `ImageFailed` handler on the preview could clear the selection and show an error.
- **Original file name** isn't carried on `ReceiptOcrResult`. If review or history needs it, raise it with those lanes.
- **The 20 MB and 3000-pixel limits** are the upload layer's choice, not part of the engine-neutral OCR contract. Tell the OCR lane.
- **Styling:** the page uses default WinUI styles and theme resources. Move to the shared `Styles/` dictionaries when UI-04 lands.
- **Home page entry point:** a "Scan a receipt" button on the dashboard is optional and belongs to the dashboard lane.
- **Drops are page-wide only.** A file dropped on the sidebar or another page isn't handled; supporting that would put drop handlers on `ShellPage` and pass the path through `INavigationAware`.

## Dependencies

- **Depends on:** APP-07 (navigation) and the INT-01 contracts (`IReceiptOcrProcessor`, `ReceiptImageInput`, `ReceiptOcrResult`, `ReceiptContractValidation`).
- **Blocks:** the review UI and anything waiting on the receipt flow entry point or on stored receipts for reprocessing. **APP-06 also affects every lane:** new code should inject `ILogger<T>` and follow the logging rules above.