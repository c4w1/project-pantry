using ProjectPantry.Core.Models;

namespace ProjectPantry.Core.Models.Receipts;

/// <summary>
/// ING-01 output: one candidate receipt entry, before non-product lines are removed.
/// Description is the printed text with price, tax flags and item codes taken off;
/// Detail holds a weight or multi-buy line printed under the item ("2.13 lb @ 0.59 /lb").
/// </summary>
public sealed record ReceiptLineItem(
    int SequenceNumber,
    string RawText,
    string Description,
    decimal? Price = null,
    string? ProductIdentifier = null,
    string? Detail = null,
    decimal? LineConfidence = null);

/// <summary>Why ING-02 decided a receipt line is not a purchased product.</summary>
public enum NonProductLineReason
{
    StoreHeader,
    StoreInfo,
    DepartmentHeader,
    Total,
    Tax,
    Payment,
    CardNumber,
    Loyalty,
    Discount,
    Footer
}

public sealed record RemovedReceiptLine(ReceiptLineItem Line, NonProductLineReason Reason);

/// <summary>ING-02 output: product lines in receipt order, plus every removed line and why.</summary>
public sealed record ReceiptLineFilterResult(
    IReadOnlyList<ReceiptLineItem> Products,
    IReadOnlyList<RemovedReceiptLine> Removed);

/// <summary>ING-04 output: a quantity printed on the receipt. Always positive; never inferred.</summary>
public sealed record ParsedQuantity(decimal Quantity, MeasurementUnit Unit);
