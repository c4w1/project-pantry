// Core/ViewModels/ReceiptUploadViewModel.cs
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

    public ReceiptUploadViewModel(IReceiptOcrProcessor ocr, IReceiptStorageService storage)
    {
        _ocr = ocr;
        _storage = storage;
    }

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
                ErrorMessage = "We couldn't read that receipt. Try a clearer, well-lit photo.";
                return;
            }

            Status = result.Status == ReceiptOcrStatus.PartiallySucceeded
                ? "Scanned, but some text may be missing."
                : "Receipt scanned.";

            // Handoff to the review lane goes here (pending the open question).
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

    private static string? ReadSignature(string path)
    {
        Span<byte> header = stackalloc byte[ImageSignature.HeaderLength];
        using var fs = File.OpenRead(path);
        var read = fs.Read(header);
        return ImageSignature.Detect(header[..read]);
    }
}