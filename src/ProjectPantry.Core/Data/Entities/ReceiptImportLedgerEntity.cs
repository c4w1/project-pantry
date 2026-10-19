namespace ProjectPantry.Core.Data.Entities;

/// <summary>
/// Records completed receipt imports so retrying the same logical import
/// does not create duplicate inventory or purchase-history rows.
/// </summary>
public sealed class ReceiptImportLedgerEntity
{
    public Guid ImportId { get; set; }

    public Guid ReceiptId { get; set; }

    /// <summary>
    /// SHA-256 fingerprint of the canonical import request.
    /// The same ImportId with different content is an idempotency conflict.
    /// </summary>
    public string Fingerprint { get; set; } = string.Empty;

    public DateTime ImportedAt { get; set; }
}