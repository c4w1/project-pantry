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

