// Core/ViewModels/ReceiptUploadViewModel.cs
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;   // drop these two if ViewModelBase's project
using CommunityToolkit.Mvvm.Input;            // already exposes them as global usings
using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.Helpers;

namespace ProjectPantry.Core.ViewModels;

public partial class ReceiptUploadViewModel : ViewModelBase
{
    private const string NoFileText = "No receipt selected";

    private static readonly Dictionary<string, string> ContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",  [".webp"] = "image/webp",
        };

    public static IReadOnlyCollection<string> AllowedExtensions => ContentTypes.Keys;
    public const long MaxBytes = 5 * 1024 * 1024;   // upload-level limit; OCR lane may want a different one

    private readonly IReceiptOcrProcessor _ocr;
    private readonly IReceiptStorageService _storage;
    private Guid _receiptId;
    private string? _contentType;
    private Guid? _reviewReceiptId;
    private ReceiptOcrStatus _reviewStatus;

    public ReceiptUploadViewModel(IReceiptOcrProcessor ocr, IReceiptStorageService storage)
    {
        _ocr = ocr;
        _storage = storage;
        ReviewedLines.CollectionChanged += OnReviewedLinesChanged;
    }

    public ObservableCollection<ReceiptOcrLineViewModel> ReviewedLines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OverallConfidenceText))]
    public partial decimal? OverallConfidence { get; set; }

    public bool HasOcrResult => ReviewedLines.Count > 0;
    public bool HasLowConfidence => ReviewedLines.Any(line => line.IsLowConfidence);
    public string OverallConfidenceText => OverallConfidence is decimal confidence
        ? $"Overall confidence: {confidence:P0}"
        : "Overall confidence unavailable";

    public IReadOnlyList<string> ReviewedRawText => ReviewedLines
        .Select(line => line.Text.Trim())
        .Where(line => !string.IsNullOrWhiteSpace(line))
        .ToList();

    public ReceiptOcrResult? ReviewedOcrResult => _reviewReceiptId is Guid receiptId && HasOcrResult
        ? new ReceiptOcrResult(receiptId,
            HasLowConfidence ? ReceiptOcrStatus.PartiallySucceeded : _reviewStatus,
            string.Join(Environment.NewLine, ReviewedRawText),
            ReviewedLines.Where(line => !string.IsNullOrWhiteSpace(line.Text))
                .Select((line, index) => new ReceiptOcrLine(index + 1, line.Text.Trim(), line.Confidence)).ToList(),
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
        ErrorMessage = string.Empty;
        Status = string.Empty;
        ClearReview();

        var ext = Path.GetExtension(path);
        if (!ContentTypes.ContainsKey(ext))
            return Reject("Please choose a JPG, PNG, or WebP image.");
        if (!File.Exists(path))
            return Reject("That file couldn't be found.");

        var length = new FileInfo(path).Length;
        if (length > MaxBytes)
            return Reject("That image is over 5 MB. Try a smaller photo.");

        string? detected;
        try { detected = ReadSignature(path); }
        catch (IOException) { return Reject("That file couldn't be read."); }
        catch (UnauthorizedAccessException) { return Reject("That file couldn't be read."); }

        if (detected is null)
            return Reject("That file isn't a valid JPG, PNG, or WebP image.");

        _receiptId = Guid.NewGuid();
        _contentType = detected;          // trust the bytes, not the extension
        SelectedFilePath = path;
        FileName = Path.GetFileName(path);
        FileSizeText = $"{length / 1024.0:N0} KB";
        return true;
    }

    /// <summary>Removes the chosen receipt and any messages (the Remove button).</summary>
    public void Clear()
    {
        _contentType = null;
        SelectedFilePath = null;
        FileName = NoFileText;
        FileSizeText = string.Empty;
        ErrorMessage = string.Empty;
        Status = string.Empty;
        ClearReview();
    }

    private bool CanSubmit() => !string.IsNullOrEmpty(SelectedFilePath);

    [RelayCommand(CanExecute = nameof(CanSubmit), IncludeCancelCommand = true)]
    private async Task SubmitAsync(CancellationToken ct)
    {
        ErrorMessage = string.Empty;
        try
        {
            StoredReceipt stored;
            try
            {
                Status = "Saving receipt…";
                stored = await _storage.SaveAsync(_receiptId, SelectedFilePath!, _contentType!, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Status = string.Empty;
                ErrorMessage = "We couldn't save a copy of that receipt. Check your disk space and try again.";
                return;
            }

            Status = "Scanning receipt…";
            await using var stream = _storage.OpenRead(stored);
            var input = new ReceiptImageInput(_receiptId, stream, stored.ContentType, FileName);

            // Our own bug if this fails (empty ID, bad content type), so no user-facing detail.
            if (ReceiptContractValidation.ValidateImage(input).Count > 0)
            {
                Status = string.Empty;
                ErrorMessage = "Something went wrong preparing that image.";
                return;
            }

            var result = await _ocr.ExtractAsync(input, ct);

            // Contract: the result's ReceiptId must match the input. ValidateOcr doesn't check that.
            if (result.ReceiptId != _receiptId
                || ReceiptContractValidation.ValidateOcr(result).Count > 0)
            {
                Status = string.Empty;
                ErrorMessage = "The scanner returned an unexpected result. Please try again.";
                return;
            }

            if (result.Status == ReceiptOcrStatus.Failed)
            {
                Status = string.Empty;
                ErrorMessage = result.ErrorCode == "ENGINE_UNAVAILABLE"
                    ? "The receipt scanner is unavailable. Please try again after restarting the app."
                    : "We couldn't read that receipt. Try a clearer, well-lit photo.";
                return;
            }

            PopulateReview(result);
            Status = result.Status == ReceiptOcrStatus.PartiallySucceeded
                ? "Review the highlighted lines before continuing."
                : "Receipt scanned. Review or edit the extracted text below.";
        }
        catch (OperationCanceledException) { Status = "Scan cancelled."; }
        catch (Exception)
        {
            Status = string.Empty;
            ErrorMessage = "Something went wrong while scanning.";
        }
    }

    private bool Reject(string message)
    {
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

    private void PopulateReview(ReceiptOcrResult result)
    {
        ClearReview();
        _reviewReceiptId = result.ReceiptId;
        _reviewStatus = result.Status;
        OverallConfidence = result.Confidence;
        foreach (var line in result.Lines ?? [])
            if (!string.IsNullOrWhiteSpace(line.Text))
                ReviewedLines.Add(new ReceiptOcrLineViewModel(line.SequenceNumber, line.Text, line.Confidence));
        if (ReviewedLines.Count == 0 && !string.IsNullOrWhiteSpace(result.Text))
            ReviewedLines.Add(new ReceiptOcrLineViewModel(1, result.Text, result.Confidence));
        NotifyReviewChanged();
    }

    private void ClearReview()
    {
        ReviewedLines.Clear();
        OverallConfidence = null;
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
        OnPropertyChanged(nameof(ReviewedRawText));
        OnPropertyChanged(nameof(ReviewedOcrResult));
    }

    private static string? ReadSignature(string path)
    {
        Span<byte> header = stackalloc byte[ImageSignature.HeaderLength];
        using var fs = File.OpenRead(path);
        var read = fs.Read(header);
        return ImageSignature.Detect(header[..read]);
    }
}
