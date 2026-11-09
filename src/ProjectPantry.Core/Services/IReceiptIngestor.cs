using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// The receipt → ingredient pipeline behind one call: filter lines, resolve learned aliases, classify
/// the rest in one batched call, validate and match names to existing ingredients. The review UI
/// confirms or corrects the items and hands them back through <see cref="ConfirmItemsAsync"/>, so the
/// same line resolves by alias next time.
/// </summary>
public interface IReceiptIngestor
{
    /// <summary>
    /// One item per purchased line, in receipt order; identical lines stay separate purchases.
    /// Non-food lines are left out. Lines with no alias and no usable classifier answer come back as
    /// <see cref="ParsedItemSource.Unresolved"/> with confidence 0 so the user can name them.
    /// </summary>
    /// <param name="store">Store name used to prefer that store's aliases; null or blank when unknown.</param>
    Task<IReadOnlyList<ParsedReceiptItem>> IngestAsync(
        string ocrText,
        string? store,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records user-confirmed or corrected items as aliases for <paramref name="store"/>. Keys are
    /// normalized again, so raw line text works too. Throws <see cref="ArgumentException"/> for a blank
    /// key or name, or a name over 100 characters.
    /// </summary>
    Task ConfirmItemsAsync(
        IReadOnlyList<ConfirmedReceiptItem> items,
        string? store,
        CancellationToken cancellationToken = default);
}
