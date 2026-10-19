using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-05. The INT-02 producer: turns an OCR result into one <see cref="ReceiptIngredientEntry"/>
/// per purchased product line.
///
/// extract lines (ING-01) → remove non-products (ING-02) → normalize names (ING-03)
/// → read quantities (ING-04) → classify (ING-06/07, scored by ING-09) → apply the
/// confirmation policy (ING-08).
///
/// Entries are never merged: two identical lines are two purchases. Each EntryId is derived from
/// the receipt ID and OCR line number, so parsing the same OCR result again gives the same IDs.
/// </summary>
public sealed class ReceiptIngredientParser : IReceiptIngredientParser
{
    private readonly IIngredientClassifier _classifier;
    private readonly ILogger<ReceiptIngredientParser> _logger;

    public ReceiptIngredientParser(IIngredientClassifier classifier, ILogger<ReceiptIngredientParser> logger)
    {
        _classifier = classifier;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ReceiptIngredientEntry>> ParseAsync(
        ReceiptOcrResult ocrResult,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ocrResult);
        cancellationToken.ThrowIfCancellationRequested();

        var errors = ReceiptContractValidation.ValidateOcr(ocrResult);
        if (errors.Count > 0)
            throw new ArgumentException($"The OCR result violates the INT-01 contract: {string.Join("; ", errors)}", nameof(ocrResult));

        if (ocrResult.Status == ReceiptOcrStatus.Failed)
        {
            _logger.LogInformation("Receipt {ReceiptId} not parsed: OCR failed", ocrResult.ReceiptId);
            return [];
        }

        var filtered = NonProductLineFilter.Filter(ReceiptLineExtractor.Extract(ocrResult));
        var products = filtered.Products
            .Select(line => (Line: line, Name: ProductNameNormalizer.Normalize(line.Description)))
            .ToList();

        if (products.Count == 0)
        {
            _logger.LogInformation("Receipt {ReceiptId} has no product lines ({RemovedCount} non-product lines)",
                ocrResult.ReceiptId, filtered.Removed.Count);
            return [];
        }

        var classifications = await _classifier.ClassifyAsync(
            products.Select(product => new ProductClassificationRequest(
                product.Line.Description, product.Name, product.Line.LineConfidence)).ToList(),
            cancellationToken);

        if (classifications.Count != products.Count)
            throw new InvalidOperationException(
                $"The ingredient classifier returned {classifications.Count} results for {products.Count} products.");

        var entries = products
            .Select((product, index) => IngredientClassificationPolicy.CreateEntry(
                StableEntryId(ocrResult.ReceiptId, product.Line.SequenceNumber),
                product.Line,
                product.Name,
                classifications[index],
                ReceiptQuantityParser.Parse(product.Line)))
            .ToList();

        _logger.LogInformation(
            "Receipt {ReceiptId} parsed: {ProductCount} products, {RemovedCount} non-product lines, {ConfirmationCount} need confirmation",
            ocrResult.ReceiptId, entries.Count, filtered.Removed.Count,
            entries.Count(entry => IngredientClassificationPolicy.RequiresConfirmation(entry.Status)));

        return entries;
    }

    /// <summary>A name-based (version 5 layout) GUID from the receipt ID and OCR line number.</summary>
    private static Guid StableEntryId(Guid receiptId, int sequenceNumber)
    {
        Span<byte> input = stackalloc byte[20];
        receiptId.TryWriteBytes(input);
        BinaryPrimitives.WriteInt32LittleEndian(input[16..], sequenceNumber);

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);

        var bytes = hash[..16];
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }
}
