using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// INT-04 consumer. Implementations must atomically persist the import ledger, inventory rows, and purchase history.
/// Repeating ImportId with the same request returns AlreadyImported; reusing it with different content conflicts.
/// A ReceiptId already in the import ledger also returns AlreadyImported under a new ImportId, so one receipt is imported once.
/// So does a receipt with the same retailer, purchase date and lines as one already imported, which is the same paper receipt scanned again.
/// A line added to the pantry either creates a row or is added to the existing row with the same ingredient, unit, storage location and expiration date.
/// </summary>
public interface IReceiptInventoryImporter
{
    Task<ReceiptInventoryImportResult> ImportAsync(ReceiptInventoryImportRequest request, CancellationToken cancellationToken = default);

    /// <summary>True when this receipt is in the import ledger, so the review page can say so before the user approves.</summary>
    Task<bool> IsReceiptImportedAsync(Guid receiptId, CancellationToken cancellationToken = default);
}