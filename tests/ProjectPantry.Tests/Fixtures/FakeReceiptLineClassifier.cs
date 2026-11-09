using ProjectPantry.Core.Models.Receipts;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>
/// Test-only <see cref="IReceiptLineClassifier"/>: answers from a table keyed by normalized line and
/// records every call, so tests can check the classifier is called once per receipt, or not at all.
/// Lines missing from the table get no result, like a model that skipped them.
/// </summary>
public sealed class FakeReceiptLineClassifier : IReceiptLineClassifier
{
    private readonly Dictionary<string, ReceiptLineClassification> _answers;

    public FakeReceiptLineClassifier(IEnumerable<ReceiptLineClassification>? answers = null)
    {
        _answers = (answers ?? Canned).ToDictionary(answer => answer.Raw, StringComparer.Ordinal);
    }

    public List<(IReadOnlyList<string> Lines, IReadOnlyList<string> KnownIngredientNames)> Calls { get; } = [];

    /// <summary>Replaces the table: return anything, including malformed or reordered results.</summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<ReceiptLineClassification>>? Respond { get; set; }

    /// <summary>Thrown from every call when set.</summary>
    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<ReceiptLineClassification>> ClassifyAsync(
        IReadOnlyList<string> lines,
        IReadOnlyList<string> knownIngredientNames,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add((lines.ToList(), knownIngredientNames.ToList()));

        if (Failure is not null)
            throw Failure;
        if (Respond is not null)
            return Task.FromResult(Respond(lines));

        IReadOnlyList<ReceiptLineClassification> results = lines
            .Where(_answers.ContainsKey)
            .Select(line => _answers[line])
            .ToList();
        return Task.FromResult(results);
    }

    /// <summary>
    /// What a model might answer for the text fixtures. Names vary in case and plurals on purpose, so the
    /// ingestor's matching to existing ingredients is exercised; "ZZQX PRDCT" is deliberately missing.
    /// </summary>
    public static IReadOnlyList<ReceiptLineClassification> Canned { get; } =
    [
        Food("BNLS CHKN BRST", "Chicken Breast", 0.93m),
        Food("BNLS CHKN BRST VALUE PK", "Chicken Breast", 0.9m),
        Food("BNLS CHKN BRST FAM PK", "chicken breasts", 0.91m),
        Food("TYSON BNLS CHKN BRST", "Chicken Breast", 0.92m),
        Food("BNLS CHKN THGH", "Chicken Thighs", 0.88m),
        Food("BANANAS", "Bananas", 0.97m),
        Food("FRIENDLY FARMS 2% MLK GAL", "Milk", 0.86m, 1m, "gal"),
        Food("HAPPY FARMS SHRD CHDR 8OZ", "Cheddar Cheese", 0.84m, 8m, "oz"),
        Food("AVOCADOS HASS", "Avocado", 0.95m),
        Food("L'OVEN FRESH WHT BREAD", "White Bread", 0.8m),
        Food("GRADE A LG EGGS 18CT", "Eggs", 0.96m, 18m, "ct"),
        NonFood("RADIANCE DISH SOAP"),
        Food("GRND BF 80/20", "Ground Beef", 0.89m, 1m, "lb"),
        Food("CUCUMBERS", "Cucumber", 0.95m),
        Food("ROMA TOMATOES", "Roma Tomatoes", 0.94m),
        Food("KRO BABY SPINACH 5OZ", "Baby Spinach", 0.9m),
        Food("KRO LARGE EGGS 12CT", "eggs", 0.95m, 12m, "count"),
        Food("YOPLAIT ORIG STRWBRY 6OZ", "Strawberry Yogurt", 0.82m),
        Food("SIMPLE TRUTH ORG BLUEBERRIES", "Blueberries", 0.93m),
        Food("KRO WHL MLK GAL", "Whole Milk", 0.9m, 1m, "gallon"),
        Food("COCA COLA 12PK 12OZ", "Cola", 0.7m, 12m, "ct"),
        Food("GV WHL MLK 1GAL", "Whole Milk", 0.92m, 1m, "gal"),
        Food("GV LG EGGS 18CT", "Eggs", 0.95m),
        Food("GV PEANUT BUTTER", "Peanut Butter", 0.97m),
        NonFood("BOUNTY PAPER TOWEL"),
        Food("DEL MONTE CORN 15OZ", "Canned Corn", 0.85m, 15m, "oz"),
        Food("GV SHRD MOZZ", "Mozzarella Cheese", 0.88m),
        Food("RED ONIONS", "Red Onion", 0.96m),
        Food("ROTEL ORIG 10OZ", "Diced Tomatoes with Green Chiles", 0.62m),
        Food("GV OLV OIL 17OZ", "Olive Oil", 0.93m, 17m, "fl oz"),
        NonFood("CLOROX WIPES 75CT"),
        Food("GV HONEY 12OZ", "Honey", 0.97m),
        Food("MILK 2% GAL", "Milk", 0.9m, 1m, "gal"),
        Food("BROCCOLI CROWNS", "broccoli", 0.88m),
        Food("CHOBANI GRK YOGURT 32OZ", "Greek Yogurts", 0.9m, 32m, "oz"),
        Food("LIMES", "Lime", 0.95m),
    ];

    public static ReceiptLineClassification Food(string raw, string name, decimal confidence, decimal? amount = null, string? unit = null)
        => new(raw, name, IsFood: true, amount, unit, confidence);

    public static ReceiptLineClassification NonFood(string raw, decimal confidence = 0.97m)
        => new(raw, null, IsFood: false, null, null, confidence);
}
