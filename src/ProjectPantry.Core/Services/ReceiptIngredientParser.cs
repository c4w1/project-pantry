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
/// A line the AI reader read (INT-01 Reading) needs neither the filter nor the classifier: the reading
/// says whether it's an item, what it's called and how much was bought, so the review page starts
/// filled in. What the user taught the app still comes first. A line the reader couldn't identify, or
/// one the user has since edited, goes through the rules like any other.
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

        var lines = ReceiptLineExtractor.Extract(ocrResult);
        var products = SelectProducts(ocrResult, lines);
        var removedCount = lines.ExceptBy(products.Select(product => product.Line.SequenceNumber), line => line.SequenceNumber).Count();

        if (products.Count == 0)
        {
            _logger.LogInformation("Receipt {ReceiptId} has no product lines ({RemovedCount} non-product lines)",
                ocrResult.ReceiptId, removedCount);
            return [];
        }

        var learned = await LookUpAliasesAsync(products, store, cancellationToken);
        var unlearned = products.Where(product => !learned.ContainsKey(product.AliasKey)).ToList();
        var toClassify = unlearned.Where(product => FromReading(product.Reading) is null).ToList();
        var classifications = await ClassifyAsync(toClassify, cancellationToken);
        var pantryNames = await LoadPantryNamesAsync(cancellationToken);

        var nextClassification = 0;
        var entries = new List<ReceiptIngredientEntry>(products.Count);
        foreach (var product in products)
        {
            var classification = learned.TryGetValue(product.AliasKey, out var alias)
                ? new IngredientClassification(IngredientMatchKind.Learned, 1m, alias.IngredientName)
                : FromReading(product.Reading) ?? classifications[nextClassification++];

            entries.Add(UsePantrySpelling(
                IngredientClassificationPolicy.CreateEntry(
                    StableEntryId(ocrResult.ReceiptId, product.Line.SequenceNumber),
                    product.Line,
                    product.Name,
                    classification,
                    product.Reading?.Quantity ?? ReceiptQuantityParser.Parse(product.Line)),
                pantryNames));
        }

        _logger.LogInformation(
            "Receipt {ReceiptId} parsed: {ProductCount} products, {LearnedCount} learned, {ReadCount} read by AI, {RemovedCount} non-product lines, {ConfirmationCount} need confirmation",
            ocrResult.ReceiptId, entries.Count, products.Count - unlearned.Count, unlearned.Count - toClassify.Count, removedCount,
            entries.Count(entry => IngredientClassificationPolicy.RequiresConfirmation(entry.Status)));

        return entries;
    }

    /// <summary>
    /// The rules decide each line unless the AI reader read it and the line still says what it read. A
    /// reading decides for all of its printed lines, so a line folded into an item can't become an item
    /// of its own, and an item the rules would drop ("SNAP PEAS") or attach to the line above
    /// ("2 @ 3.09 BANANAS") stays. The rules still see every line, because what they make of one depends
    /// on what's around it: an edited store name is only recognised by coming before the first price.
    /// </summary>
    private static List<Product> SelectProducts(ReceiptOcrResult ocrResult, IReadOnlyList<ReceiptLineItem> lines)
    {
        var (readings, readLines) = CurrentReadings(ocrResult);
        var extracted = lines.ToDictionary(line => line.SequenceNumber);

        return NonProductLineFilter.Filter(lines).Products
            .Where(line => !readLines.Contains(line.SequenceNumber))
            .Select(line => CreateProduct(line, reading: null))
            .Concat(readings
                .Where(read => read.Value.IsPurchasedItem)
                .Select(read => CreateProduct(extracted.GetValueOrDefault(read.Key) ?? ItemAsPrinted(read.Key, read.Value), read.Value)))
            .OrderBy(product => product.Line.SequenceNumber)
            .ToList();
    }

    /// <summary>
    /// A reading applies only while every line it read is there, unedited and in order. That one rule
    /// covers editing an item, editing or removing its quantity line, and the renumbering after a removal.
    /// Returns each current reading under its first line's number, and the numbers of all their lines.
    /// </summary>
    private static (Dictionary<int, ReceiptLineReading> Readings, HashSet<int> ReadLines) CurrentReadings(ReceiptOcrResult ocrResult)
    {
        var readings = new Dictionary<int, ReceiptLineReading>();
        var readLines = new HashSet<int>();
        var lines = ocrResult.Lines?.OrderBy(line => line.SequenceNumber).ToList() ?? [];

        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Reading is not { } reading || !StillSaysWhatWasRead(lines, i, reading))
                continue;

            readings[lines[i].SequenceNumber] = reading;
            readLines.UnionWith(lines.Skip(i).Take(reading.PrintedLines.Count).Select(line => line.SequenceNumber));
            i += reading.PrintedLines.Count - 1;
        }

        return (readings, readLines);
    }

    private static bool StillSaysWhatWasRead(IReadOnlyList<ReceiptOcrLine> lines, int start, ReceiptLineReading reading)
        => reading.PrintedLines.Count > 0
           && start + reading.PrintedLines.Count <= lines.Count
           && reading.PrintedLines.Select((text, offset) => lines[start + offset].Text == text).All(same => same);

    /// <summary>For an item the extractor had no line for, such as a code and a price with no letters.</summary>
    private static ReceiptLineItem ItemAsPrinted(int sequenceNumber, ReceiptLineReading reading)
        => new(sequenceNumber, reading.PrintedLines[0], reading.PrintedLines[0], reading.Price);

    /// <summary>What the AI reader said a line is. Null if it didn't say, which leaves the line to the classifier.</summary>
    private static IngredientClassification? FromReading(ReceiptLineReading? reading) => reading switch
    {
        { IsFood: false } => new IngredientClassification(IngredientMatchKind.AiReader, 1m, IsNonFood: true),
        { Name: { } name } => new IngredientClassification(IngredientMatchKind.AiReader, 1m, ProductNameNormalizer.ToTitleCase(name)),
        _ => null
    };

    private static Product CreateProduct(ReceiptLineItem line, ReceiptLineReading? reading)
        => new(line, ProductNameNormalizer.Normalize(line.Description), ProductNameNormalizer.AliasKey(line.Description), reading);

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

    private sealed record Product(ReceiptLineItem Line, string Name, string AliasKey, ReceiptLineReading? Reading);
}
