using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// ING-05. The INT-02 producer: turns an OCR result into one <see cref="ReceiptIngredientEntry"/>
/// per purchased product line.
///
/// extract lines (ING-01) → remove non-products (ING-02) → normalize names (ING-03)
/// → read quantities (ING-04) → look up learned aliases, store-specific first → classify the
/// rest (ING-06/07, scored by ING-09) → apply the confirmation policy (ING-08) → reuse the
/// pantry's spelling of each name.
///
/// A learned line skips the classifier and needs no confirmation. Failing to read aliases or the
/// pantry's names only loses those two steps: the receipt still parses from the dictionary.
///
/// Entries are never merged: two identical lines are two purchases. Each EntryId is derived from
/// the receipt ID and OCR line number, so parsing the same OCR result again gives the same IDs.
/// </summary>
public sealed class ReceiptIngredientParser : IReceiptIngredientParser
{
    private readonly IIngredientClassifier _classifier;
    private readonly IAliasRepository _aliases;
    private readonly IIngredientRepository _ingredients;
    private readonly ILogger<ReceiptIngredientParser> _logger;

    public ReceiptIngredientParser(
        IIngredientClassifier classifier,
        IAliasRepository aliases,
        IIngredientRepository ingredients,
        ILogger<ReceiptIngredientParser> logger)
    {
        _classifier = classifier;
        _aliases = aliases;
        _ingredients = ingredients;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ReceiptIngredientEntry>> ParseAsync(
        ReceiptOcrResult ocrResult,
        string? store = null,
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
            .Select(line => new Product(line, ProductNameNormalizer.Normalize(line.Description), ProductNameNormalizer.AliasKey(line.Description)))
            .ToList();

        if (products.Count == 0)
        {
            _logger.LogInformation("Receipt {ReceiptId} has no product lines ({RemovedCount} non-product lines)",
                ocrResult.ReceiptId, filtered.Removed.Count);
            return [];
        }

        var learned = await LookUpAliasesAsync(products, store, cancellationToken);
        var unlearned = products.Where(product => !learned.ContainsKey(product.AliasKey)).ToList();
        var classifications = await ClassifyAsync(unlearned, cancellationToken);
        var pantryNames = await LoadPantryNamesAsync(cancellationToken);

        var nextClassification = 0;
        var entries = new List<ReceiptIngredientEntry>(products.Count);
        foreach (var product in products)
        {
            var classification = learned.TryGetValue(product.AliasKey, out var alias)
                ? new IngredientClassification(IngredientMatchKind.Learned, 1m, alias.IngredientName)
                : classifications[nextClassification++];

            entries.Add(UsePantrySpelling(
                IngredientClassificationPolicy.CreateEntry(
                    StableEntryId(ocrResult.ReceiptId, product.Line.SequenceNumber),
                    product.Line,
                    product.Name,
                    classification,
                    ReceiptQuantityParser.Parse(product.Line)),
                pantryNames));
        }

        _logger.LogInformation(
            "Receipt {ReceiptId} parsed: {ProductCount} products, {LearnedCount} learned, {RemovedCount} non-product lines, {ConfirmationCount} need confirmation",
            ocrResult.ReceiptId, entries.Count, products.Count - unlearned.Count, filtered.Removed.Count,
            entries.Count(entry => IngredientClassificationPolicy.RequiresConfirmation(entry.Status)));

        return entries;
    }

    private async Task<IReadOnlyDictionary<string, IngredientAliasEntity>> LookUpAliasesAsync(
        IReadOnlyList<Product> products,
        string? store,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _aliases.LookupAsync(products.Select(product => product.AliasKey).ToList(), store, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not read learned aliases; using the dictionary for every line");
            return new Dictionary<string, IngredientAliasEntity>();
        }
    }

    private async Task<IReadOnlyList<IngredientClassification>> ClassifyAsync(
        IReadOnlyList<Product> products,
        CancellationToken cancellationToken)
    {
        if (products.Count == 0)
            return [];

        var classifications = await _classifier.ClassifyAsync(
            products.Select(product => new ProductClassificationRequest(
                product.Line.Description, product.Name, product.Line.LineConfidence)).ToList(),
            cancellationToken);

        if (classifications.Count != products.Count)
            throw new InvalidOperationException(
                $"The ingredient classifier returned {classifications.Count} results for {products.Count} products.");

        return classifications;
    }

    private async Task<IReadOnlyList<string>> LoadPantryNamesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return (await _ingredients.GetAllAsync(cancellationToken)).Select(ingredient => ingredient.Name).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not read pantry ingredient names; keeping the names as classified");
            return [];
        }
    }

    /// <summary>
    /// Keeps "Chicken Breast" and "chicken breasts" from becoming two ingredients. A name nobody is asked
    /// to confirm folds only case, plurals and spacing; a suggestion the user must confirm may also correct
    /// a misspelling, because a wrong guess there ("Mustard" for "Custard") is seen before it is saved.
    /// </summary>
    private static ReceiptIngredientEntry UsePantrySpelling(ReceiptIngredientEntry entry, IReadOnlyList<string> pantryNames)
    {
        switch (entry.Status)
        {
            case ReceiptIngredientStatus.Classified when entry.IngredientName is { } name:
                var sameName = IngredientNameMatcher.MatchSameName(name, pantryNames) ?? name;
                return entry with { IngredientName = sameName, SuggestedIngredientName = sameName };

            case ReceiptIngredientStatus.Uncertain or ReceiptIngredientStatus.Unresolved when entry.SuggestedIngredientName is { } suggestion:
                return entry with { SuggestedIngredientName = IngredientNameMatcher.Match(suggestion, pantryNames) ?? suggestion };

            default:
                return entry;
        }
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

    private sealed record Product(ReceiptLineItem Line, string Name, string AliasKey);
}
