using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Receipts;

/// <summary>Reviewed receipt data. Reuse ImportId for every retry of the same logical import.</summary>
public sealed record ReceiptInventoryImportRequest(
    Guid ImportId,
    Guid ReceiptId,
    IReadOnlyList<ReceiptIngredientEntry> Entries,
    DateOnly? PurchaseDate = null,
    RetailerIdentificationResult? Retailer = null);

public enum InventoryImportAction
{
    InventoryRowCreated,
    InventoryRowUpdated,
    PurchaseHistoryOnlyMissingQuantity,
    PurchaseHistoryOnlyNotSelected,
    PurchaseHistoryOnlyUnresolvedOrNonFood
}

/// <summary>Reported effect for a reviewed receipt line. Existing stock rows are not overwritten or merged.</summary>
public sealed record InventoryImportChange(
    Guid EntryId,
    string? IngredientName,
    InventoryImportAction Action,
    decimal? Quantity,
    MeasurementUnit? Unit,
    int? InventoryItemId = null);

/// <summary>Purchase record data to persist separately from current pantry stock.</summary>
public sealed record PurchaseHistoryRecord(
    Guid ImportId,
    Guid ReceiptId,
    Guid EntryId,
    string ReceiptDescription,
    string? IngredientName,
    ReceiptIngredientStatus ClassificationStatus,
    string? ProductIdentifier,
    decimal? Quantity,
    MeasurementUnit? Unit,
    DateOnly? PurchaseDate,
    string? RetailerName,
    int? IngredientId = null,
    int? InventoryItemId = null,
    int? OcrLineSequenceNumber = null);

public enum ReceiptInventoryImportStatus
{
    Imported,
    AlreadyImported,
    ValidationFailed,
    IdempotencyConflict,
    Failed
}

public enum ReceiptImportIssueCode
{
    InvalidRequest,
    InvalidEntry,
    PersistenceError,
    IdempotencyConflict
}

public sealed record ReceiptImportIssue(ReceiptImportIssueCode Code, string Message, Guid? EntryId = null);

/// <summary>Result of one atomic import attempt. AlreadyImported has no new effects.</summary>
public sealed record ReceiptInventoryImportResult(
    ReceiptInventoryImportStatus Status,
    IReadOnlyList<InventoryImportChange> InventoryChanges,
    IReadOnlyList<PurchaseHistoryRecord> PurchaseHistoryRecords,
    IReadOnlyList<ReceiptImportIssue> Issues);

/// <summary>Reusable contract checks; these do not depend on a UI, OCR engine, or database.</summary>
public static class ReceiptContractValidation
{
    public static IReadOnlyList<string> ValidateImage(ReceiptImageInput input)
    {
        var errors = new List<string>();
        if (input.ReceiptId == Guid.Empty) errors.Add("ReceiptId must not be empty.");
        if (input.Content is null || !input.Content.CanRead) errors.Add("Image content must be a readable stream.");
        if (string.IsNullOrWhiteSpace(input.ContentType) || !input.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            errors.Add("ContentType must identify an image.");
        return errors;
    }

    public static IReadOnlyList<string> ValidateOcr(ReceiptOcrResult result)
    {
        var errors = new List<string>();
        if (result.ReceiptId == Guid.Empty) errors.Add("ReceiptId must not be empty.");
        if (result.Status != ReceiptOcrStatus.Failed && string.IsNullOrWhiteSpace(result.Text))
            errors.Add("Successful OCR results must contain extracted text.");
        if (result.Status == ReceiptOcrStatus.Failed && string.IsNullOrWhiteSpace(result.ErrorCode) && string.IsNullOrWhiteSpace(result.ErrorMessage))
            errors.Add("Failed OCR results must include error information.");
        ValidateConfidence(result.Confidence, "OCR confidence", errors);
        if (result.Lines is not null)
        {
            if (result.Lines.Any(line => line.SequenceNumber < 1)) errors.Add("OCR line sequence numbers must be positive.");
            if (result.Lines.Select(line => line.SequenceNumber).Distinct().Count() != result.Lines.Count)
                errors.Add("OCR line sequence numbers must be unique.");
            foreach (var line in result.Lines) ValidateConfidence(line.Confidence, "Line confidence", errors);
        }
        return errors;
    }

    public static IReadOnlyList<string> ValidateIngredient(ReceiptIngredientEntry entry)
    {
        var errors = new List<string>();
        if (entry.EntryId == Guid.Empty) errors.Add("EntryId must not be empty.");
        if (string.IsNullOrWhiteSpace(entry.ReceiptDescription)) errors.Add("ReceiptDescription is required.");
        if (entry.Quantity is <= 0) errors.Add("Quantity must be greater than zero when provided.");
        if (entry.Quantity.HasValue != entry.Unit.HasValue) errors.Add("Quantity and Unit must either both be provided or both be absent.");
        if (entry.OcrLineSequenceNumber is <= 0) errors.Add("OcrLineSequenceNumber must be positive when provided.");
        if (entry.IngredientName?.Length > 100) errors.Add("IngredientName must not exceed 100 characters.");
        if (entry.Status is ReceiptIngredientStatus.Classified or ReceiptIngredientStatus.UserCorrected
            && string.IsNullOrWhiteSpace(entry.IngredientName))
            errors.Add("Classified and user-corrected entries require IngredientName.");
        if (entry.IncludeInInventory && entry.Status is not (ReceiptIngredientStatus.Classified or ReceiptIngredientStatus.UserCorrected))
            errors.Add("Only classified or user-corrected entries may be included in inventory.");
        ValidateConfidence(entry.ClassificationConfidence, "Classification confidence", errors);
        return errors;
    }

    public static IReadOnlyList<string> ValidateRetailer(RetailerIdentificationResult retailer)
    {
        var errors = new List<string>();
        if (retailer.Status == RetailerIdentificationStatus.Identified && string.IsNullOrWhiteSpace(retailer.NormalizedName))
            errors.Add("Identified retailers require NormalizedName.");
        if (retailer.Status != RetailerIdentificationStatus.Identified && retailer.NormalizedName is not null)
            errors.Add("Only identified retailers may provide NormalizedName.");
        if (retailer.Status == RetailerIdentificationStatus.Failed && string.IsNullOrWhiteSpace(retailer.ErrorCode) && string.IsNullOrWhiteSpace(retailer.ErrorMessage))
            errors.Add("Failed retailer identification must include error information.");
        ValidateConfidence(retailer.Confidence, "Retailer confidence", errors);
        return errors;
    }

    public static IReadOnlyList<string> ValidateImportRequest(ReceiptInventoryImportRequest request)
    {
        var errors = new List<string>();
        if (request.ImportId == Guid.Empty) errors.Add("ImportId must not be empty.");
        if (request.ReceiptId == Guid.Empty) errors.Add("ReceiptId must not be empty.");
        if (request.Entries is null || request.Entries.Count == 0) errors.Add("At least one receipt entry is required.");
        else
        {
            if (request.Entries.Select(entry => entry.EntryId).Distinct().Count() != request.Entries.Count)
                errors.Add("EntryId values must be unique within an import.");
            foreach (var entry in request.Entries)
            {
                errors.AddRange(ValidateIngredient(entry).Select(error => $"Entry {entry.EntryId}: {error}"));
                if (entry.ExpirationDate < request.PurchaseDate)
                    errors.Add($"Entry {entry.EntryId}: ExpirationDate must not be before PurchaseDate.");
            }
        }
        if (request.Retailer is not null)
            errors.AddRange(ValidateRetailer(request.Retailer).Select(error => $"Retailer: {error}"));
        return errors;
    }

    private static void ValidateConfidence(decimal? confidence, string label, ICollection<string> errors)
    {
        if (confidence is < 0 or > 1) errors.Add($"{label} must be between 0 and 1.");
    }
}