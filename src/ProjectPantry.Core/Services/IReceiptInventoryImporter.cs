using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// INT-04 consumer. Implementations must atomically persist the import ledger, inventory rows, and purchase history.
/// Repeating ImportId with the same request returns AlreadyImported; reusing it with different content conflicts.
/// </summary>
public interface IReceiptInventoryImporter
{
    Task<ReceiptInventoryImportResult> ImportAsync(ReceiptInventoryImportRequest request, CancellationToken cancellationToken = default);
}