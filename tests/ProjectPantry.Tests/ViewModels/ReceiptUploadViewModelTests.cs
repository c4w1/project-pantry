// tests/ProjectPantry.Tests/ViewModels/ReceiptUploadViewModelTests.cs
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;
using Xunit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ProjectPantry.Tests.ViewModels;

/// <summary>
/// REC-01 tests. The ViewModel is constructed directly with a fake IReceiptOcrProcessor
/// (never through the DI container). Files live in a per-test temp folder, never in
/// %LOCALAPPDATA%. Image bytes are irrelevant because the fake never decodes them.
/// </summary>
public sealed class ReceiptUploadViewModelTests : IDisposable
{
    private static readonly byte[] JpegHeader = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] PngHeader  = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static readonly byte[] WebpHeader = [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50];
    private static readonly byte[] HeicHeader = [0, 0, 0, 0x18, .. "ftypheic"u8];

    private readonly string _dir;
    private readonly FakeReceiptOcrProcessor _ocr = new();
    private readonly FakeReceiptImagePreparer _imagePreparer = new();
    private readonly FakeNavigationService _navigation = new();
    private readonly ReceiptStorageService _storage;
    private readonly ReceiptUploadViewModel _vm;

    public ReceiptUploadViewModelTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pantry-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _storage = new ReceiptStorageService(Path.Combine(_dir, "stored"));
        _vm = new ReceiptUploadViewModel(_ocr, _storage, _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* best-effort cleanup */ }
        catch (UnauthorizedAccessException) { }
    }

    private string CreateFile(string name, long length = 16, byte[]? header = null)
    {
        header ??= Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".png"  => PngHeader,
            ".webp" => WebpHeader,
            _       => JpegHeader,
        };
        var path = Path.Combine(_dir, name);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        fs.Write(header);
        fs.SetLength(Math.Max(length, header.Length));
        return path;
    }

    private async Task SubmitAsync() => await _vm.SubmitCommand.ExecuteAsync(null);

    // ---------------------------------------------------------------- initial state

    [Fact]
    public void InitialState_HasNoSelection_AndCannotSubmit()
    {
        Assert.Null(_vm.SelectedFilePath);
        Assert.Equal("No receipt selected", _vm.FileName);
        Assert.False(_vm.HasError);
        Assert.Equal(string.Empty, _vm.Status);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
    }

    // ---------------------------------------------------------------- file selection

    [Fact]
    public void ReportFileFailure_LogsTheExceptionAndShowsAFriendlyError()
    {
        var logger = new CapturingLogger<ReceiptUploadViewModel>();
        var vm = new ReceiptUploadViewModel(_ocr, _storage, _imagePreparer, _navigation, logger);
        vm.SetReceiptFile(CreateFile("receipt.jpg"));
        var failure = new InvalidOperationException("raw picker text");

        vm.ReportFileFailure(failure);

        Assert.True(vm.HasError);
        Assert.DoesNotContain("raw picker text", vm.ErrorMessage);
        Assert.Null(vm.SelectedFilePath);
        Assert.False(vm.SubmitCommand.CanExecute(null));
        var entry = Assert.Single(logger.Entries, e => e.Level == LogLevel.Error);
        Assert.Same(failure, entry.Exception);
    }

    [Fact]
    public void SetReceiptFile_ValidJpg_AcceptsAndEnablesSubmit()
    {
        var path = CreateFile("receipt.jpg");

        var accepted = _vm.SetReceiptFile(path);

        Assert.True(accepted);
        Assert.Equal(path, _vm.SelectedFilePath);
        Assert.Equal("receipt.jpg", _vm.FileName);
        Assert.False(_vm.HasError);
        Assert.True(_vm.SubmitCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("receipt.txt")]
    [InlineData("receipt.pdf")]
    [InlineData("receipt.gif")]
    [InlineData("receipt")]
    public void SetReceiptFile_UnsupportedExtension_IsRejected(string fileName)
    {
        var path = CreateFile(fileName);

        var accepted = _vm.SetReceiptFile(path);

        Assert.False(accepted);
        Assert.True(_vm.HasError);
        Assert.Contains("JPG, PNG, WebP, or HEIC", _vm.ErrorMessage);
        Assert.Null(_vm.SelectedFilePath);
        Assert.Equal("No receipt selected", _vm.FileName);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public void SetReceiptFile_MissingFile_IsRejected()
    {
        var path = Path.Combine(_dir, "does-not-exist.jpg");

        var accepted = _vm.SetReceiptFile(path);

        Assert.False(accepted);
        Assert.True(_vm.HasError);
        Assert.Contains("couldn't be found", _vm.ErrorMessage);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public void SetReceiptFile_OverSizeLimit_IsRejected()
    {
        var path = CreateFile("huge.jpg", ReceiptUploadViewModel.MaxBytes + 1);

        var accepted = _vm.SetReceiptFile(path);

        Assert.False(accepted);
        Assert.True(_vm.HasError);
        Assert.Contains("20 MB", _vm.ErrorMessage);
        Assert.Null(_vm.SelectedFilePath);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public void SetReceiptFile_ExactlyAtSizeLimit_IsAccepted()
    {
        var path = CreateFile("edge.jpg", ReceiptUploadViewModel.MaxBytes);

        Assert.True(_vm.SetReceiptFile(path));
        Assert.False(_vm.HasError);
    }

    [Fact]
    public void SetReceiptFile_RejectionAfterAcceptance_ClearsThePreviousSelection()
    {
        Assert.True(_vm.SetReceiptFile(CreateFile("good.jpg")));
        Assert.True(_vm.SubmitCommand.CanExecute(null));

        Assert.False(_vm.SetReceiptFile(CreateFile("bad.txt")));

        Assert.Null(_vm.SelectedFilePath);
        Assert.Equal("No receipt selected", _vm.FileName);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public void SetReceiptFile_ValidFileAfterRejection_ClearsTheError()
    {
        _vm.SetReceiptFile(CreateFile("bad.txt"));
        Assert.True(_vm.HasError);

        _vm.SetReceiptFile(CreateFile("good.png"));

        Assert.False(_vm.HasError);
        Assert.Equal(string.Empty, _vm.ErrorMessage);
    }

    [Fact]
    public void ErrorMessageChange_RaisesPropertyChangedForHasError()
    {
        var raised = new List<string?>();
        _vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _vm.SetReceiptFile(CreateFile("bad.txt"));

        Assert.Contains(nameof(ReceiptUploadViewModel.HasError), raised);
    }

    [Fact]
    public void SetReceiptFile_TextFileRenamedToJpg_IsRejected()
    {
        var path = CreateFile("fake.jpg", header: "just some text"u8.ToArray());

        Assert.False(_vm.SetReceiptFile(path));
        Assert.True(_vm.HasError);
        Assert.Contains("isn't a valid", _vm.ErrorMessage);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task Submit_PngContentWithJpgExtension_IsSentAsPng()
    {
        _vm.SetReceiptFile(CreateFile("actually-png.jpg", header: PngHeader));

        await SubmitAsync();

        Assert.Equal("image/png", _ocr.LastInput!.ContentType);
    }

    [Fact]
    public void SetReceiptFile_EmptyFile_IsRejected()
    {
        var path = Path.Combine(_dir, "empty.png");
        File.WriteAllBytes(path, []);

        Assert.False(_vm.SetReceiptFile(path));
        Assert.True(_vm.HasError);
    }

    // ---------------------------------------------------------------- what OCR receives (INT-01 input)

    [Theory]
    [InlineData("receipt.jpg", "image/jpeg")]
    [InlineData("receipt.jpeg", "image/jpeg")]
    [InlineData("receipt.PNG", "image/png")]
    [InlineData("receipt.webp", "image/webp")]
    public async Task Submit_MapsExtensionToContentType(string fileName, string expectedContentType)
    {
        _vm.SetReceiptFile(CreateFile(fileName));

        await SubmitAsync();

        Assert.NotNull(_ocr.LastInput);
        Assert.Equal(expectedContentType, _ocr.LastInput!.ContentType);
    }

    [Fact]
    public async Task Submit_SendsOnlyTheFileName_NeverTheFullPath()
    {
        var path = CreateFile("walmart-oct12.jpg");
        _vm.SetReceiptFile(path);

        await SubmitAsync();

        Assert.Equal("walmart-oct12.jpg", _ocr.LastInput!.FileName);
        Assert.DoesNotContain(_dir, _ocr.LastInput.FileName!);
    }

    [Fact]
    public async Task Submit_BuildsInputThatPassesContractValidation()
    {
        IReadOnlyList<string>? errors = null;
        _ocr.Respond = input =>
        {
            // Validate while the stream is still open; ValidateImage checks CanRead.
            errors = ReceiptContractValidation.ValidateImage(input);
            return new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, "text");
        };
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.NotNull(errors);
        Assert.Empty(errors!);
        Assert.NotEqual(Guid.Empty, _ocr.LastInput!.ReceiptId);
    }

    [Fact]
    public async Task Submit_StreamIsReadableDuringCall_AndDisposedAfterwards()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_ocr.StreamWasReadableDuringCall);
        Assert.NotNull(_ocr.CapturedStream);
        Assert.False(_ocr.CapturedStream!.CanRead);   // the ViewModel kept ownership and disposed it
    }

    // ---------------------------------------------------------------- ReceiptId lifetime

    [Fact]
    public async Task Submit_SameFileTwice_ReusesTheReceiptId()
    {
        var ids = new List<Guid>();
        _ocr.Respond = input =>
        {
            ids.Add(input.ReceiptId);
            return new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, "text");
        };
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();
        await SubmitAsync();

        Assert.Equal(2, ids.Count);
        Assert.Equal(ids[0], ids[1]);
    }

    [Fact]
    public async Task Submit_AfterPickingADifferentFile_UsesANewReceiptId()
    {
        var ids = new List<Guid>();
        _ocr.Respond = input =>
        {
            ids.Add(input.ReceiptId);
            return new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, "text");
        };

        _vm.SetReceiptFile(CreateFile("first.jpg"));
        await SubmitAsync();
        _vm.SetReceiptFile(CreateFile("second.jpg"));
        await SubmitAsync();

        Assert.Equal(2, ids.Count);
        Assert.NotEqual(ids[0], ids[1]);
    }

    // ---------------------------------------------------------------- OCR outcomes

    [Fact]
    public async Task Submit_Succeeded_ShowsScannedStatusAndNoError()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.False(_vm.HasError);
        Assert.StartsWith("Receipt scanned.", _vm.Status);
    }

    [Fact]
    public async Task Submit_PartiallySucceeded_ShowsPartialStatusAndNoError()
    {
        _ocr.Respond = input => new ReceiptOcrResult(
            input.ReceiptId, ReceiptOcrStatus.PartiallySucceeded, "WALMART\nMil");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.False(_vm.HasError);
        Assert.Contains("highlighted lines", _vm.Status);
    }

    [Fact]
    public async Task Submit_FailedResult_ShowsFriendlyMessage_WithoutLeakingDiagnostics()
    {
        _ocr.Respond = input => new ReceiptOcrResult(
            input.ReceiptId, ReceiptOcrStatus.Failed, string.Empty,
            ErrorCode: "ENGINE_TIMEOUT", ErrorMessage: @"timed out reading C:\secret\receipt.jpg");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_vm.HasError);
        Assert.Contains("couldn't read that receipt", _vm.ErrorMessage);
        Assert.DoesNotContain("ENGINE_TIMEOUT", _vm.ErrorMessage + _vm.Status);
        Assert.DoesNotContain("secret", _vm.ErrorMessage + _vm.Status);
        Assert.Equal(string.Empty, _vm.Status);
    }

    [Fact]
    public async Task Submit_OnArm64_SaysScanningIsNotSupportedThere()
    {
        _ocr.Respond = i => new ReceiptOcrResult(i.ReceiptId, ReceiptOcrStatus.Failed, "",
            ErrorCode: TesseractReceiptOcrProcessor.UnsupportedArchitectureErrorCode, ErrorMessage: "no ARM64 build");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.StartsWith("Receipt scanning isn't supported on ARM64 yet.", _vm.ErrorMessage);
        Assert.DoesNotContain("went wrong", _vm.ErrorMessage);
    }

    [Fact]
    public async Task Submit_FailedResultWithoutErrorInfo_IsTreatedAsContractViolation()
    {
        // ValidateOcr requires Failed results to carry ErrorCode or ErrorMessage.
        _ocr.Respond = input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Failed, string.Empty);
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_vm.HasError);
        Assert.Contains("unexpected result", _vm.ErrorMessage);
    }

    [Fact]
    public async Task Submit_ResultForADifferentReceiptId_IsTreatedAsContractViolation()
    {
        _ocr.Respond = _ => new ReceiptOcrResult(Guid.NewGuid(), ReceiptOcrStatus.Succeeded, "text");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_vm.HasError);
        Assert.Contains("unexpected result", _vm.ErrorMessage);
        Assert.Equal(string.Empty, _vm.Status);
    }

    [Fact]
    public async Task Submit_SucceededWithEmptyText_IsTreatedAsContractViolation()
    {
        _ocr.Respond = input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, string.Empty);
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_vm.HasError);
        Assert.Contains("unexpected result", _vm.ErrorMessage);
    }

    [Fact]
    public async Task Submit_PartialResultWithBlankText_IsTreatedAsContractViolation()
    {
        _ocr.Respond = input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.PartiallySucceeded, "   ");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_vm.HasError);
        Assert.Contains("unexpected result", _vm.ErrorMessage);
    }

    // ---------------------------------------------------------------- cancellation and exceptions

    [Fact]
    public async Task Submit_Cancelled_ShowsCancelledStatusAndNoError()
    {
        _ocr.ThrowOnExtract = new OperationCanceledException();
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.False(_vm.HasError);
        Assert.Equal("Scan cancelled.", _vm.Status);
    }

    [Fact]
    public async Task Submit_OcrThrows_ShowsGenericError_WithoutLeakingExceptionDetails()
    {
        _ocr.ThrowOnExtract = new InvalidOperationException(@"boom at C:\Users\someone\receipt.jpg");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_vm.HasError);
        Assert.Contains("went wrong while scanning", _vm.ErrorMessage);
        Assert.DoesNotContain("boom", _vm.ErrorMessage + _vm.Status);
        Assert.DoesNotContain("someone", _vm.ErrorMessage + _vm.Status);
        Assert.Equal(string.Empty, _vm.Status);
    }

    [Fact]
    public async Task Submit_AfterAFailure_ClearsTheErrorOnTheNextSuccessfulScan()
    {
        _ocr.ThrowOnExtract = new InvalidOperationException("transient");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();
        Assert.True(_vm.HasError);

        _ocr.ThrowOnExtract = null;
        await SubmitAsync();

        Assert.False(_vm.HasError);
        Assert.StartsWith("Receipt scanned.", _vm.Status);
    }

    [Fact]
    public void InitialState_HasNoFile_IsEmpty_AndHasNoFileSizeText()
    {
        Assert.False(_vm.HasFile);
        Assert.True(_vm.IsEmpty);
        Assert.Equal(string.Empty, _vm.FileSizeText);
    }

    [Fact]
    public void SetReceiptFile_ValidFile_SetsHasFileAndClearsIsEmpty()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        Assert.True(_vm.HasFile);
        Assert.False(_vm.IsEmpty);
    }

    [Fact]
    public void SetReceiptFile_ValidFile_SetsFileSizeTextInKilobytes()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg", length: 5 * 1024));

        Assert.Equal("5 KB", _vm.FileSizeText);
    }

    [Fact]
    public void SetReceiptFile_ReplacedByAnotherFile_UpdatesFileSizeText()
    {
        _vm.SetReceiptFile(CreateFile("small.jpg", length: 5 * 1024));
        _vm.SetReceiptFile(CreateFile("bigger.png", length: 10 * 1024));

        Assert.Equal("10 KB", _vm.FileSizeText);
        Assert.Equal("bigger.png", _vm.FileName);
    }

    [Fact]
    public void SetReceiptFile_ValidFile_RaisesPropertyChangedForHasFileAndIsEmpty()
    {
        var raised = new List<string?>();
        _vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        Assert.Contains(nameof(ReceiptUploadViewModel.HasFile), raised);
        Assert.Contains(nameof(ReceiptUploadViewModel.IsEmpty), raised);
        Assert.Contains(nameof(ReceiptUploadViewModel.FileSizeText), raised);
    }

    [Fact]
    public void SetReceiptFile_RejectionAfterAcceptance_ClearsFileSizeText_AndFlipsFlagsBack()
    {
        _vm.SetReceiptFile(CreateFile("good.jpg", length: 5 * 1024));
        Assert.True(_vm.HasFile);

        _vm.SetReceiptFile(CreateFile("bad.txt"));

        Assert.False(_vm.HasFile);
        Assert.True(_vm.IsEmpty);
        Assert.Equal(string.Empty, _vm.FileSizeText);
    }

    [Fact]
    public void Clear_ResetsSelectionAndFileInfo_AndDisablesSubmit()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg", length: 5 * 1024));
        Assert.True(_vm.SubmitCommand.CanExecute(null));

        _vm.Clear();

        Assert.Null(_vm.SelectedFilePath);
        Assert.Equal("No receipt selected", _vm.FileName);
        Assert.Equal(string.Empty, _vm.FileSizeText);
        Assert.False(_vm.HasFile);
        Assert.True(_vm.IsEmpty);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public void Clear_RemovesAnErrorMessage()
    {
        _vm.SetReceiptFile(CreateFile("bad.txt"));
        Assert.True(_vm.HasError);

        _vm.Clear();

        Assert.False(_vm.HasError);
        Assert.Equal(string.Empty, _vm.ErrorMessage);
    }

    [Fact]
    public async Task Clear_RemovesTheStatusText()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();
        Assert.StartsWith("Receipt scanned.", _vm.Status);

        _vm.Clear();

        Assert.Equal(string.Empty, _vm.Status);
    }

    [Fact]
    public void Clear_RaisesPropertyChangedForHasFileAndIsEmpty()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        var raised = new List<string?>();
        _vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _vm.Clear();

        Assert.Contains(nameof(ReceiptUploadViewModel.HasFile), raised);
        Assert.Contains(nameof(ReceiptUploadViewModel.IsEmpty), raised);
        Assert.Contains(nameof(ReceiptUploadViewModel.FileSizeText), raised);
    }

    [Fact]
    public void Clear_OnAnEmptyViewModel_DoesNotThrow_AndStaysEmpty()
    {
        _vm.Clear();

        Assert.True(_vm.IsEmpty);
        Assert.False(_vm.HasError);
        Assert.Equal("No receipt selected", _vm.FileName);
    }

    [Fact]
    public async Task Clear_ThenPickingTheSameFileAgain_WorksAndUsesANewReceiptId()
    {
        var ids = new List<Guid>();
        _ocr.Respond = input =>
        {
            ids.Add(input.ReceiptId);
            return new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, "text");
        };
        var path = CreateFile("receipt.jpg");

        _vm.SetReceiptFile(path);
        await SubmitAsync();
        _vm.Clear();
        Assert.True(_vm.SetReceiptFile(path));
        await SubmitAsync();

        Assert.Equal(2, ids.Count);
        Assert.NotEqual(ids[0], ids[1]);
    }

    [Fact]
    public async Task Submit_SavesACopyUnderTheReceiptId()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        var stored = _storage.Find(_ocr.LastInput!.ReceiptId);
        Assert.NotNull(stored);
        Assert.Equal("image/jpeg", stored!.ContentType);
    }

    [Fact]
    public async Task Submit_DeletesTheStoredCopy_WhenOcrFails()
    {
        _ocr.Respond = i => new ReceiptOcrResult(i.ReceiptId, ReceiptOcrStatus.Failed, "", ErrorCode: "X");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.Null(_storage.Find(_ocr.LastInput!.ReceiptId));
    }

    [Fact]
    public async Task Submit_DeletesTheStoredCopy_WhenTheResultBreaksTheContract()
    {
        _ocr.Respond = i => new ReceiptOcrResult(i.ReceiptId, ReceiptOcrStatus.Succeeded, "");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.True(_vm.HasError);
        Assert.Null(_storage.Find(_ocr.LastInput!.ReceiptId));
    }

    [Fact]
    public async Task Submit_DeletesTheStoredCopy_WhenOcrThrows()
    {
        _ocr.ThrowOnExtract = new InvalidOperationException("engine fell over");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.Null(_storage.Find(_ocr.LastInput!.ReceiptId));
    }

    [Fact]
    public async Task Submit_DeletesTheStoredCopy_WhenTheScanIsCancelled()
    {
        var ocr = new GatedOcrProcessor();
        var vm = new ReceiptUploadViewModel(ocr, _storage, _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("receipt.jpg"));

        var scan = vm.SubmitCommand.ExecuteAsync(null);
        await ocr.Started.Task;
        Assert.NotNull(_storage.Find(ocr.ReceiptId));
        vm.SubmitCancelCommand.Execute(null);
        ocr.Release.SetResult();
        await scan;

        Assert.Equal("Scan cancelled.", vm.Status);
        Assert.Null(_storage.Find(ocr.ReceiptId));
    }

    [Fact]
    public async Task Clear_DeletesTheStoredCopyOfTheScannedReceipt()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();
        var receiptId = _ocr.LastInput!.ReceiptId;
        Assert.NotNull(_storage.Find(receiptId));

        _vm.Clear();

        Assert.Null(_storage.Find(receiptId));
    }

    [Fact]
    public async Task Clear_DuringAScan_DeletesTheStoredCopyOnceTheScanStops()
    {
        var ocr = new GatedOcrProcessor();
        var vm = new ReceiptUploadViewModel(ocr, _storage, _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("receipt.jpg"));

        var scan = vm.SubmitCommand.ExecuteAsync(null);
        await ocr.Started.Task;
        vm.Clear();
        ocr.Release.SetResult();
        await scan;

        Assert.Null(_storage.Find(ocr.ReceiptId));
    }

    [Fact]
    public async Task ChoosingAnotherFile_DeletesTheStoredCopyOfTheReceiptItReplaces()
    {
        _vm.SetReceiptFile(CreateFile("first.jpg"));
        await SubmitAsync();
        var firstId = _ocr.LastInput!.ReceiptId;

        _vm.SetReceiptFile(CreateFile("second.jpg"));

        Assert.Null(_storage.Find(firstId));
    }

    [Fact]
    public async Task Clear_KeepsTheStoredCopy_OnceTheReceiptWentToClassification()
    {
        // The receipt may have been imported by then, and purchase history refers to it by ID.
        RespondWithLines("WALMART", "MILK 3.48");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();
        var receiptId = _ocr.LastInput!.ReceiptId;
        _vm.ClassifyIngredientsCommand.Execute(null);

        _vm.Clear();

        Assert.NotNull(_storage.Find(receiptId));
    }

    [Fact]
    public async Task Submit_FailedRescan_KeepsTheStoredCopyBehindTheScanStillOnThePage()
    {
        RespondWithLines("WALMART", "MILK 3.48");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();
        var receiptId = _ocr.LastInput!.ReceiptId;

        _ocr.ThrowOnExtract = new InvalidOperationException("engine fell over");
        await SubmitAsync();

        Assert.True(_vm.HasOcrResult);
        Assert.NotNull(_storage.Find(receiptId));
    }

    [Fact]
    public async Task Submit_StorageFailure_ShowsSaveError_AndNeverCallsOcr()
    {
        var blocker = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(blocker, "x");                      // storage root that is a file => save throws
        var vm = new ReceiptUploadViewModel(_ocr, new ReceiptStorageService(blocker), _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.True(vm.HasError);
        Assert.Contains("save a copy", vm.ErrorMessage);
        Assert.Null(_ocr.LastInput);
    }

    // ---------------------------------------------------------------- handoff to classification (UI-08)

    private void RespondWithLines(params string[] lines)
        => _ocr.Respond = input => new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, string.Join('\n', lines),
            lines.Select((text, i) => new ReceiptOcrLine(i + 1, text, 0.95m)).ToList(), 0.95m);

    [Fact]
    public void ClassifyIngredients_IsDisabled_BeforeAScan()
    {
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        Assert.False(_vm.ClassifyIngredientsCommand.CanExecute(null));
    }

    [Fact]
    public async Task ClassifyIngredients_NavigatesToClassification_WithTheEditedLines()
    {
        RespondWithLines("WALMART", "KRFT SHRD CHDR 2.98 N", "GV WHL MLK 3.48 N");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();

        _vm.ReviewedLines[1].Text = "KRFT SHRD CHDR 8OZ 2.98 N";
        _vm.RemoveReviewedLineCommand.Execute(_vm.ReviewedLines[2]);
        Assert.True(_vm.ClassifyIngredientsCommand.CanExecute(null));
        _vm.ClassifyIngredientsCommand.Execute(null);

        Assert.Equal(typeof(IngredientClassificationViewModel), _navigation.LastTarget);
        var sent = Assert.IsType<ReceiptOcrResult>(_navigation.LastParameter);
        Assert.Equal(_ocr.LastInput!.ReceiptId, sent.ReceiptId);
        Assert.Equal(["WALMART", "KRFT SHRD CHDR 8OZ 2.98 N"], sent.Lines!.Select(line => line.Text));
        Assert.Empty(ReceiptContractValidation.ValidateOcr(sent));
    }

    [Fact]
    public async Task ClassifyIngredients_IsDisabled_AfterAFailedScan()
    {
        _ocr.Respond = i => new ReceiptOcrResult(i.ReceiptId, ReceiptOcrStatus.Failed, "", ErrorCode: "X");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.False(_vm.ClassifyIngredientsCommand.CanExecute(null));
    }

    [Fact]
    public async Task ClassifyIngredients_IsDisabled_WhenEveryLineIsRemoved()
    {
        RespondWithLines("MILK 3.48");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();
        var raised = false;
        _vm.ClassifyIngredientsCommand.CanExecuteChanged += (_, _) => raised = true;

        _vm.RemoveReviewedLineCommand.Execute(_vm.ReviewedLines[0]);

        Assert.True(raised);
        Assert.False(_vm.ClassifyIngredientsCommand.CanExecute(null));
    }

    [Fact]
    public async Task ClassifyIngredients_IsDisabled_WhileAScanIsRunning_AndAfterChoosingAnotherFile()
    {
        RespondWithLines("MILK 3.48");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();

        bool? canClassifyDuringScan = null;
        _ocr.Respond = input =>
        {
            canClassifyDuringScan = _vm.ClassifyIngredientsCommand.CanExecute(null);
            return new ReceiptOcrResult(input.ReceiptId, ReceiptOcrStatus.Succeeded, "MILK 3.48", [new ReceiptOcrLine(1, "MILK 3.48")]);
        };
        await SubmitAsync();
        Assert.False(canClassifyDuringScan);
        Assert.True(_vm.ClassifyIngredientsCommand.CanExecute(null));

        _vm.SetReceiptFile(CreateFile("another.jpg"));
        Assert.False(_vm.ClassifyIngredientsCommand.CanExecute(null));
    }

    // ---------------------------------------------------------------- large photos and HEIC

    [Fact]
    public void The_upload_limit_is_20_MB()
    {
        Assert.Equal(20 * 1024 * 1024, ReceiptUploadViewModel.MaxBytes);
    }

    [Fact]
    public void A_photo_over_the_old_5_MB_limit_is_accepted()
    {
        Assert.True(_vm.SetReceiptFile(CreateFile("large.jpg", 6 * 1024 * 1024)));
        Assert.False(_vm.HasError);
    }

    [Theory]
    [InlineData("photo.heic")]
    [InlineData("photo.heif")]
    [InlineData("PHOTO.HEIC")]
    public void SetReceiptFile_HeicWithADecoder_IsAccepted(string fileName)
    {
        Assert.True(_vm.SetReceiptFile(CreateFile(fileName, header: HeicHeader)));
        Assert.False(_vm.HasError);
        Assert.True(_vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public void SetReceiptFile_HeicWithoutADecoder_AsksForAJpg()
    {
        _imagePreparer.CanReadHeif = false;

        var accepted = _vm.SetReceiptFile(CreateFile("photo.heic", header: HeicHeader));

        Assert.False(accepted);
        Assert.Contains("Export it as a JPG", _vm.ErrorMessage);
        Assert.Null(_vm.SelectedFilePath);
    }

    [Fact]
    public void SetReceiptFile_HeicRenamedToJpg_StillNeedsADecoder()
    {
        _imagePreparer.CanReadHeif = false;

        Assert.False(_vm.SetReceiptFile(CreateFile("photo.jpg", header: HeicHeader)));
        Assert.Contains("Export it as a JPG", _vm.ErrorMessage);
    }

    [Fact]
    public void SetReceiptFile_JpgNamedHeic_NeedsNoDecoder()
    {
        _imagePreparer.CanReadHeif = false;

        Assert.True(_vm.SetReceiptFile(CreateFile("photo.heic", header: JpegHeader)));
    }

    [Fact]
    public void SetReceiptFile_AnotherFormatNamedHeic_IsRejected()
    {
        Assert.False(_vm.SetReceiptFile(CreateFile("video.heic", header: [0, 0, 0, 0x18, .. "ftypisom"u8])));
        Assert.Contains("valid", _vm.ErrorMessage);
    }

    [Fact]
    public void The_file_picker_offers_HEIC()
    {
        Assert.Contains(".heic", ReceiptUploadViewModel.AllowedExtensions);
        Assert.Contains(".heif", ReceiptUploadViewModel.AllowedExtensions);
    }

    [Fact]
    public async Task Submit_AsksForTheImageAtTheOcrSizeLimit()
    {
        var path = CreateFile("receipt.jpg");
        _vm.SetReceiptFile(path);

        await SubmitAsync();

        Assert.Equal((path, "image/jpeg", ReceiptUploadViewModel.MaxOcrLongEdgePixels), _imagePreparer.LastCall);
    }

    [Fact]
    public async Task Submit_ConvertedHeic_IsStoredAndScannedAsThePng()
    {
        var converted = CreateFile("converted.png", length: 64);
        _imagePreparer.Respond = _ => new PreparedReceiptImage(converted, "image/png", IsTemporary: true);
        var original = CreateFile("photo.heic", header: HeicHeader);
        _vm.SetReceiptFile(original);

        await SubmitAsync();

        Assert.False(_vm.HasError);
        Assert.Equal("image/png", _ocr.LastInput!.ContentType);
        var stored = _storage.Find(_ocr.LastInput.ReceiptId);
        Assert.Equal("image/png", stored!.ContentType);
        Assert.Equal(64, new FileInfo(stored.Path).Length);
        Assert.False(File.Exists(converted));
        Assert.True(File.Exists(original));
    }

    [Fact]
    public async Task Submit_ShrunkPhoto_IsStoredInsteadOfTheOriginal()
    {
        var shrunk = CreateFile("shrunk.jpg", length: 64);
        _imagePreparer.Respond = _ => new PreparedReceiptImage(shrunk, "image/jpeg", IsTemporary: true);
        var original = CreateFile("large.jpg", length: 128);
        _vm.SetReceiptFile(original);

        await SubmitAsync();

        var stored = _storage.Find(_ocr.LastInput!.ReceiptId);
        Assert.Equal(64, new FileInfo(stored!.Path).Length);
        Assert.False(File.Exists(shrunk));
        Assert.True(File.Exists(original));
    }

    [Fact]
    public async Task Submit_ImageNeedingNoChange_LeavesTheUsersFileInPlace()
    {
        var path = CreateFile("receipt.jpg");
        _vm.SetReceiptFile(path);

        await SubmitAsync();

        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Submit_DeletesTheTemporaryImage_WhenSavingFails()
    {
        var blocker = Path.Combine(_dir, "not-a-folder");
        File.WriteAllText(blocker, "x");
        var converted = CreateFile("converted.png");
        _imagePreparer.Respond = _ => new PreparedReceiptImage(converted, "image/png", IsTemporary: true);
        var vm = new ReceiptUploadViewModel(_ocr, new ReceiptStorageService(blocker), _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("photo.heic", header: HeicHeader));

        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Contains("save a copy", vm.ErrorMessage);
        Assert.False(File.Exists(converted));
    }

    [Fact]
    public async Task Submit_HeicThatCannotBeConverted_AsksForAJpgAndNeverCallsOcr()
    {
        var failure = new InvalidOperationException("HEVC codec not found");
        var logger = new CapturingLogger<ReceiptUploadViewModel>();
        _imagePreparer.Throw = failure;
        var vm = new ReceiptUploadViewModel(_ocr, _storage, _imagePreparer, _navigation, logger);
        vm.SetReceiptFile(CreateFile("photo.heic", header: HeicHeader));

        await vm.SubmitCommand.ExecuteAsync(null);

        Assert.Contains("Export it as a JPG", vm.ErrorMessage);
        Assert.DoesNotContain("codec", vm.ErrorMessage);
        Assert.Equal(string.Empty, vm.Status);
        Assert.Null(_ocr.LastInput);
        Assert.Same(failure, Assert.Single(logger.Entries, e => e.Level == LogLevel.Error).Exception);
    }

    [Fact]
    public async Task Submit_OtherImageThatCannotBePrepared_ScansTheOriginal()
    {
        _imagePreparer.Throw = new InvalidOperationException("no WebP decoder");
        _vm.SetReceiptFile(CreateFile("receipt.webp"));

        await SubmitAsync();

        Assert.False(_vm.HasError);
        Assert.Equal("image/webp", _ocr.LastInput!.ContentType);
        Assert.NotNull(_storage.Find(_ocr.LastInput.ReceiptId));
    }

    [Fact]
    public async Task Submit_CancelledWhilePreparing_ShowsCancelledAndNeverCallsOcr()
    {
        _imagePreparer.Throw = new OperationCanceledException();
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));

        await SubmitAsync();

        Assert.Equal("Scan cancelled.", _vm.Status);
        Assert.False(_vm.HasError);
        Assert.Null(_ocr.LastInput);
    }

    // ---------------------------------------------------------------- coming back, and starting clean

    [Fact]
    public async Task Edited_lines_are_still_there_after_the_handoff_to_classification()
    {
        // The page is cached, so going Back returns to this same ViewModel.
        RespondWithLines("WALMART", "KRFT SHRD CHDR 2.98 N");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();
        _vm.ReviewedLines[1].Text = "KRFT SHRD CHDR 8OZ 2.98 N";

        _vm.ClassifyIngredientsCommand.Execute(null);

        Assert.Equal(["WALMART", "KRFT SHRD CHDR 8OZ 2.98 N"], _vm.ReviewedRawText);
        Assert.Equal("receipt.jpg", _vm.FileName);
        Assert.True(_vm.ClassifyIngredientsCommand.CanExecute(null));
    }

    [Fact]
    public async Task Clear_starts_clean_after_a_scan()
    {
        RespondWithLines("WALMART", "MILK 3.48");
        _vm.SetReceiptFile(CreateFile("receipt.jpg"));
        await SubmitAsync();

        _vm.Clear();

        Assert.False(_vm.HasOcrResult);
        Assert.Empty(_vm.ReviewedLines);
        Assert.False(_vm.HasFile);
        Assert.Equal(string.Empty, _vm.Status);
        Assert.False(_vm.SubmitCommand.CanExecute(null));
        Assert.False(_vm.ClassifyIngredientsCommand.CanExecute(null));
    }

    [Fact]
    public async Task Clear_during_a_scan_cancels_it_and_keeps_its_result_off_the_clean_page()
    {
        var ocr = new GatedOcrProcessor();
        var vm = new ReceiptUploadViewModel(ocr, _storage, _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("receipt.jpg"));

        var scan = vm.SubmitCommand.ExecuteAsync(null);
        await ocr.Started.Task;
        vm.Clear();
        Assert.True(ocr.Token.IsCancellationRequested);

        ocr.Release.SetResult();
        await scan;

        Assert.False(vm.HasOcrResult);
        Assert.Equal(string.Empty, vm.Status);
        Assert.False(vm.HasError);
        Assert.False(vm.HasFile);
    }

    [Fact]
    public async Task Failure_of_a_scan_abandoned_by_Clear_is_not_shown()
    {
        var ocr = new GatedOcrProcessor { Failure = new InvalidOperationException("engine fell over") };
        var vm = new ReceiptUploadViewModel(ocr, _storage, _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("receipt.jpg"));

        var scan = vm.SubmitCommand.ExecuteAsync(null);
        await ocr.Started.Task;
        vm.Clear();
        ocr.Release.SetResult();
        await scan;

        Assert.False(vm.HasError);
        Assert.Equal(string.Empty, vm.Status);
    }

    [Fact]
    public async Task Choosing_another_file_during_a_scan_keeps_the_new_file_and_drops_the_old_result()
    {
        var ocr = new GatedOcrProcessor();
        var vm = new ReceiptUploadViewModel(ocr, _storage, _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("first.jpg"));

        var scan = vm.SubmitCommand.ExecuteAsync(null);
        await ocr.Started.Task;
        var accepted = vm.SetReceiptFile(CreateFile("second.jpg"));
        ocr.Release.SetResult();
        await scan;

        Assert.True(accepted);
        Assert.Equal("second.jpg", vm.FileName);
        Assert.False(vm.HasOcrResult);
        Assert.False(vm.HasError);
        Assert.Equal(string.Empty, vm.Status);
        Assert.True(vm.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task Cancel_button_still_reports_the_cancelled_scan()
    {
        var ocr = new GatedOcrProcessor();
        var vm = new ReceiptUploadViewModel(ocr, _storage, _imagePreparer, _navigation, NullLogger<ReceiptUploadViewModel>.Instance);
        vm.SetReceiptFile(CreateFile("receipt.jpg"));

        var scan = vm.SubmitCommand.ExecuteAsync(null);
        await ocr.Started.Task;
        vm.SubmitCancelCommand.Execute(null);
        ocr.Release.SetResult();
        await scan;

        Assert.Equal("Scan cancelled.", vm.Status);
        Assert.False(vm.HasOcrResult);
        Assert.True(vm.HasFile);
    }

    /// <summary>Holds the scan open and ignores cancellation until released, like an OCR engine mid-page.</summary>
    private sealed class GatedOcrProcessor : IReceiptOcrProcessor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public Guid ReceiptId { get; private set; }
        public Exception? Failure { get; init; }

        public async Task<ReceiptOcrResult> ExtractAsync(ReceiptImageInput image, CancellationToken cancellationToken = default)
        {
            Token = cancellationToken;
            ReceiptId = image.ReceiptId;
            Started.TrySetResult();
            await Release.Task;

            if (Failure is not null)
                throw Failure;

            return new ReceiptOcrResult(image.ReceiptId, ReceiptOcrStatus.Succeeded, "MILK 3.48", [new ReceiptOcrLine(1, "MILK 3.48")]);
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public Type? LastTarget { get; private set; }
        public object? LastParameter { get; private set; }

        public bool CanGoBack => false;
        public Type? CurrentViewModelType => LastTarget;
        public event EventHandler<Type>? Navigated;

        public bool NavigateTo<TViewModel>(object? parameter = null) where TViewModel : class
            => NavigateTo(typeof(TViewModel), parameter);

        public bool NavigateTo(Type viewModelType, object? parameter = null)
        {
            LastTarget = viewModelType;
            LastParameter = parameter;
            Navigated?.Invoke(this, viewModelType);
            return true;
        }

        public bool GoBack() => false;
    }
}