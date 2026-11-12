// Core/ViewModels/ReceiptUploadViewModel.cs
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;   // drop these two if ViewModelBase's project
using CommunityToolkit.Mvvm.Input;            // already exposes them as global usings
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.Helpers;

using Microsoft.Extensions.Logging;

namespace ProjectPantry.Core.ViewModels;

public partial class ReceiptUploadViewModel : ViewModelBase
{
    private const string NoFileText = "No receipt selected";

    private static readonly Dictionary<string, string> ContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",  [".webp"] = "image/webp",
            [".heic"] = "image/heic", [".heif"] = "image/heif",
        };

    public static IReadOnlyCollection<string> AllowedExtensions => ContentTypes.Keys;
    public const long MaxBytes = 20 * 1024 * 1024;   // upload-level limit; phone photos can be this large

    /// <summary>Longer photos are shrunk to this before OCR. Receipt text stays well above the size Tesseract needs.</summary>
    public const int MaxOcrLongEdgePixels = 3000;

    private const string HeifUnreadableMessage = "This PC can't read that HEIC photo. Export it as a JPG and try again.";

    private readonly IReceiptOcrProcessor _ocr;
    private readonly IReceiptStorageService _storage;
    private readonly IReceiptImagePreparer _imagePreparer;
    private readonly INavigationService _navigation;
    private readonly ILogger<ReceiptUploadViewModel> _logger;

    private Guid _receiptId;
    private string? _contentType;
    private Guid? _reviewReceiptId;
    private ReceiptOcrStatus _reviewStatus;

    // Once a receipt has gone to classification it may have been imported, and purchase history
    // refers to it by this ID. From then on its stored copy is no longer this page's to delete.
    private Guid? _handedOffReceiptId;

    public ReceiptUploadViewModel(IReceiptOcrProcessor ocr, IReceiptStorageService storage, IReceiptImagePreparer imagePreparer,
        INavigationService navigation, ILogger<ReceiptUploadViewModel> logger)
    {
        _ocr = ocr;
        _storage = storage;
        _imagePreparer = imagePreparer;
        _navigation = navigation;
        _logger = logger;
        ReviewedLines.CollectionChanged += OnReviewedLinesChanged;
        SubmitCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAsyncRelayCommand.IsRunning)) ClassifyIngredientsCommand.NotifyCanExecuteChanged();
        };
    }

    public ObservableCollection<ReceiptOcrLineViewModel> ReviewedLines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverallConfidenceText))]
    public partial decimal? OverallConfidence { get; set; }

    public bool HasOcrResult => ReviewedLines.Count > 0;
    public bool HasLowConfidence => ReviewedLines.Any(line => line.IsLowConfidence);
    public string OverallConfidenceText => IsReadByAi
        ? ReceiptOcrLineViewModel.ReadByAiText
        : OverallConfidence is decimal confidence
            ? $"Overall confidence: {confidence:P0}"
            : "Overall confidence unavailable";

    private bool IsReadByAi => ReviewedLines.Any(line => line.Reading is not null);

    /// <summary>A message about this scan that doesn't stop it being used, such as prices that don't add up.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReviewNote))]
    public partial string ReviewNote { get; set; } = string.Empty;

    public bool HasReviewNote => !string.IsNullOrEmpty(ReviewNote);

    public IReadOnlyList<string> ReviewedRawText => ReviewedLines
        .Select(line => line.Text.Trim())
        .Where(line => !string.IsNullOrWhiteSpace(line))
        .ToList();

    public ReceiptOcrResult? ReviewedOcrResult => _reviewReceiptId is Guid receiptId && HasOcrResult
        ? new ReceiptOcrResult(receiptId,
            HasLowConfidence ? ReceiptOcrStatus.PartiallySucceeded : _reviewStatus,
            string.Join(Environment.NewLine, ReviewedRawText),
            ReviewedLines.Where(line => !string.IsNullOrWhiteSpace(line.Text))
                .Select((line, index) => new ReceiptOcrLine(index + 1, line.Text.Trim(), line.Confidence, line.Reading)).ToList(),
            OverallConfidence)
        : null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SubmitCommand))]
    [NotifyPropertyChangedFor(nameof(HasFile))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial string? SelectedFilePath { get; set; }

    [ObservableProperty]
    public partial string FileName { get; set; } = NoFileText;

    [ObservableProperty]
    public partial string FileSizeText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Status { get; set; } = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasFile => SelectedFilePath is not null;
    public bool IsEmpty => !HasFile;   // x:Bind has no "not", so this lives here where it's testable

    public bool SetReceiptFile(string path)
    {
        AbandonScan();
        ErrorMessage = string.Empty;
        Status = string.Empty;
        DeleteReviewedCopy();
        ClearReview();

        var ext = Path.GetExtension(path);
        if (!ContentTypes.ContainsKey(ext))
            return Reject("Please choose a JPG, PNG, WebP, or HEIC image.");
        if (!File.Exists(path))
            return Reject("That file couldn't be found.");

        var length = new FileInfo(path).Length;
        if (length > MaxBytes)
            return Reject($"That image is over {MaxBytes / (1024 * 1024)} MB. Try a smaller photo.");

        string? detected;
        try { detected = ReadSignature(path); }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Could not read the selected receipt file");   // LOG
            return Reject("That file couldn't be read.");
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Access denied reading the selected receipt file");   // LOG
            return Reject("That file couldn't be read.");
        }

        if (detected is null) 
        {
            return Reject("That file isn't a valid JPG, PNG, WebP, or HEIC image.");
        }

        if (ImageSignature.IsHeif(detected) && !_imagePreparer.CanReadHeif)
            return Reject(HeifUnreadableMessage);

        _receiptId = Guid.NewGuid();
        _logger.LogDebug("Receipt {ReceiptId} selected: {ContentType}, {Bytes} bytes", _receiptId, detected, length);
        
        _contentType = detected;          // trust the bytes, not the extension
        SelectedFilePath = path;
        FileName = Path.GetFileName(path);
        FileSizeText = $"{length / 1024.0:N0} KB";
        return true;
    }

    /// <summary>Logs a failure in the page's file picker or drop handling and shows it.</summary>
    public void ReportFileFailure(Exception exception)
    {
        _logger.LogError(exception, "Could not open the chosen receipt file");
        Reject("That file couldn't be opened. Please try again.");
    }

    /// <summary>
    /// Removes the chosen receipt, its scan and any messages, stopping a scan that is still running.
    /// Used by the Remove button and when a new navigation reuses the cached page.
    /// </summary>
    public void Clear()
    {
        AbandonScan();
        _contentType = null;
        SelectedFilePath = null;
        FileName = NoFileText;
        FileSizeText = string.Empty;
        ErrorMessage = string.Empty;
        Status = string.Empty;
        DeleteReviewedCopy();
        ClearReview();
    }

    private bool CanSubmit() => !string.IsNullOrEmpty(SelectedFilePath);

    [RelayCommand(CanExecute = nameof(CanSubmit), IncludeCancelCommand = true)]
    private async Task SubmitAsync(CancellationToken ct)
    {
        // Clear or a newly chosen file can take over the page during an await. This scan then has
        // nothing left to report, because what's on the page is no longer the file it is reading.
        var receiptId = _receiptId;
        var sourcePath = SelectedFilePath!;
        var contentType = _contentType!;
        var fileName = FileName;

        void Show(string status, string error = "") => ShowIfCurrent(receiptId, status, error);

        ErrorMessage = string.Empty;
        ReviewNote = string.Empty;
        var scanned = false;
        try
        {
            var stored = await PrepareAndStoreAsync(receiptId, sourcePath, contentType, ct);
            if (stored is null)
                return;

            Show("Scanning receipt…");
            await using var stream = _storage.OpenRead(stored);
            var input = new ReceiptImageInput(receiptId, stream, stored.ContentType, fileName);

            var imageErrors = ReceiptContractValidation.ValidateImage(input);
            if (imageErrors.Count > 0)
            {
                _logger.LogError("Image input for receipt {ReceiptId} failed contract validation: {Errors}",
                    receiptId, string.Join("; ", imageErrors));
                Show(string.Empty, "Something went wrong preparing that image.");
                return;
            }

            var result = await _ocr.ExtractAsync(input, ct);

            // The engine only checks the token between lines, so it can finish a cancelled scan.
            ct.ThrowIfCancellationRequested();

            var ocrErrors = ReceiptContractValidation.ValidateOcr(result);
            if (result.ReceiptId != receiptId || ocrErrors.Count > 0)
            {
                _logger.LogError(
                    "OCR result for receipt {ReceiptId} violated the contract (result ID {ResultReceiptId}): {Errors}",
                    receiptId, result.ReceiptId, string.Join("; ", ocrErrors));
                Show(string.Empty, "The scanner returned an unexpected result. Please try again.");
                return;
            }

            if (result.Status == ReceiptOcrStatus.Failed)
            {
                _logger.LogWarning("OCR failed for receipt {ReceiptId}: {ErrorCode} {ErrorMessage}",
                    receiptId, result.ErrorCode, result.ErrorMessage);
                ReviewNote = result.ReviewNote ?? string.Empty;
                Show(string.Empty, result.ErrorCode switch
                {
                    TesseractReceiptOcrProcessor.UnsupportedArchitectureErrorCode =>
                        "Receipt scanning isn't supported on ARM64 yet. To scan on this PC, turn on Read receipts with AI in Settings.",
                    "ENGINE_UNAVAILABLE" =>
                        "The receipt scanner is unavailable. Please try again after restarting the app.",
                    _ => "We couldn't read that receipt. Try a clearer, well-lit photo."
                });
                return;
            }

            PopulateReview(result);
            scanned = true;
            _logger.LogInformation("Receipt {ReceiptId} scanned with status {OcrStatus} ({LineCount} lines)",
                receiptId, result.Status, ReviewedLines.Count);
            Show(result.Status == ReceiptOcrStatus.PartiallySucceeded && !IsReadByAi
                ? "Review the highlighted lines before continuing."
                : "Receipt scanned. Review or edit the extracted text below.");
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Scan of receipt {ReceiptId} was cancelled", receiptId);
            Show("Scan cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected failure scanning receipt {ReceiptId}", receiptId);
            Show(string.Empty, "Something went wrong while scanning.");
        }
        finally
        {
            // A scan that failed or was cancelled leaves nothing to review, so its copy isn't kept.
            // The exception is a rescan of a receipt whose earlier scan is still on the page.
            // This runs after the stream above is closed, which Windows needs before it can delete.
            if (!scanned && _reviewReceiptId != receiptId)
                DeleteStoredCopy(receiptId);
        }
    }

    /// <summary>Deletes the copy behind the scan on the page, when the user removes or replaces the receipt.</summary>
    private void DeleteReviewedCopy()
    {
        if (_reviewReceiptId is Guid receiptId)
            DeleteStoredCopy(receiptId);
    }

    private void DeleteStoredCopy(Guid receiptId)
    {
        if (receiptId == Guid.Empty || receiptId == _handedOffReceiptId)
            return;

        try
        {
            _storage.Delete(receiptId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete the stored copy of receipt {ReceiptId}", receiptId);
        }
    }

    /// <summary>
    /// Converts or shrinks the image if it needs it and saves the result, which is what OCR reads.
    /// Returns null if that failed, having told the user why.
    /// </summary>
    private async Task<StoredReceipt?> PrepareAndStoreAsync(
        Guid receiptId, string sourcePath, string contentType, CancellationToken ct)
    {
        PreparedReceiptImage prepared;
        try
        {
            ShowIfCurrent(receiptId, "Preparing image…");
            prepared = await _imagePreparer.PrepareAsync(sourcePath, contentType, MaxOcrLongEdgePixels, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (ImageSignature.IsHeif(contentType))
            {
                _logger.LogError(ex, "Could not convert HEIC receipt {ReceiptId}", receiptId);
                ShowIfCurrent(receiptId, string.Empty, HeifUnreadableMessage);
                return null;
            }

            // The scanner has its own decoders, and Windows only reads WebP with an optional
            // extension installed, so the original may well scan even though this failed.
            _logger.LogWarning(ex, "Could not prepare receipt {ReceiptId}; scanning the original image", receiptId);
            prepared = new PreparedReceiptImage(sourcePath, contentType, IsTemporary: false);
        }

        try
        {
            ShowIfCurrent(receiptId, "Saving receipt…");
            var stored = await _storage.SaveAsync(receiptId, prepared.Path, prepared.ContentType, ct);
            _logger.LogDebug("Receipt {ReceiptId} saved to local storage", receiptId);
            return stored;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Could not save receipt {ReceiptId} to local storage", receiptId);
            ShowIfCurrent(receiptId, string.Empty, "We couldn't save a copy of that receipt. Check your disk space and try again.");
            return null;
        }
        finally
        {
            if (prepared.IsTemporary)
                TryDelete(prepared.Path);
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete a temporary receipt image");
        }
    }

    private void ShowIfCurrent(Guid receiptId, string status, string error = "")
    {
        if (_receiptId != receiptId)
            return;

        Status = status;
        ErrorMessage = error;
    }

    /// <summary>Called when the page moves on from the current file, so a running scan stops and can't report back.</summary>
    private void AbandonScan()
    {
        _receiptId = Guid.Empty;
        if (SubmitCommand.IsRunning)
            SubmitCommand.Cancel();
    }

    private bool Reject(string message)
    {
        _logger.LogDebug("Receipt file rejected: {Reason}", message);
        AbandonScan();
        _contentType = null;
        SelectedFilePath = null;
        FileName = NoFileText;
        FileSizeText = string.Empty;
        ErrorMessage = message;
        return false;
    }

    [RelayCommand]
    private void AddReviewedLine()
    {
        var nextSequence = ReviewedLines.Count == 0 ? 1 : ReviewedLines.Max(line => line.SequenceNumber) + 1;
        ReviewedLines.Add(new ReceiptOcrLineViewModel(nextSequence, "New line", null));
    }

    [RelayCommand]
    private void RemoveReviewedLine(ReceiptOcrLineViewModel? line)
    {
        if (line is not null) ReviewedLines.Remove(line);
    }

    private bool CanClassifyIngredients() => !SubmitCommand.IsRunning
        && ReviewedOcrResult is { } result && ReceiptContractValidation.ValidateOcr(result).Count == 0;

    /// <summary>Handoff to ingredient classification (UI-08) with the user-reviewed lines.</summary>
    [RelayCommand(CanExecute = nameof(CanClassifyIngredients))]
    private void ClassifyIngredients()
    {
        if (ReviewedOcrResult is not { } result) return;
        _logger.LogInformation("Receipt {ReceiptId} sent to ingredient classification ({LineCount} lines)",
            result.ReceiptId, result.Lines?.Count ?? 0);
        _handedOffReceiptId = result.ReceiptId;
        _navigation.NavigateTo<IngredientClassificationViewModel>(result);
    }

    private void PopulateReview(ReceiptOcrResult result)
    {
        ClearReview();
        _reviewReceiptId = result.ReceiptId;
        _reviewStatus = result.Status;
        OverallConfidence = result.Confidence;
        ReviewNote = result.ReviewNote ?? string.Empty;
        foreach (var line in result.Lines ?? [])
            if (!string.IsNullOrWhiteSpace(line.Text))
                ReviewedLines.Add(new ReceiptOcrLineViewModel(line.SequenceNumber, line.Text, line.Confidence, line.Reading));
        if (ReviewedLines.Count == 0 && !string.IsNullOrWhiteSpace(result.Text))
            ReviewedLines.Add(new ReceiptOcrLineViewModel(1, result.Text, result.Confidence));
        NotifyReviewChanged();
    }

    private void ClearReview()
    {
        ReviewedLines.Clear();
        OverallConfidence = null;
        ReviewNote = string.Empty;
        _reviewReceiptId = null;
        _reviewStatus = ReceiptOcrStatus.Failed;
        NotifyReviewChanged();
    }

    private void OnReviewedLinesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null) foreach (ReceiptOcrLineViewModel line in e.OldItems) line.PropertyChanged -= OnReviewLinePropertyChanged;
        if (e.NewItems is not null) foreach (ReceiptOcrLineViewModel line in e.NewItems) line.PropertyChanged += OnReviewLinePropertyChanged;
        NotifyReviewChanged();
    }

    private void OnReviewLinePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReceiptOcrLineViewModel.Text) or nameof(ReceiptOcrLineViewModel.Confidence)) NotifyReviewChanged();
    }

    private void NotifyReviewChanged()
    {
        OnPropertyChanged(nameof(HasOcrResult));
        OnPropertyChanged(nameof(HasLowConfidence));
        OnPropertyChanged(nameof(OverallConfidenceText));
        OnPropertyChanged(nameof(ReviewedRawText));
        OnPropertyChanged(nameof(ReviewedOcrResult));
        ClassifyIngredientsCommand.NotifyCanExecuteChanged();
    }

    private static string? ReadSignature(string path)
    {
        Span<byte> header = stackalloc byte[ImageSignature.HeaderLength];
        using var fs = File.OpenRead(path);
        var read = fs.Read(header);
        return ImageSignature.Detect(header[..read]);
    }
}
