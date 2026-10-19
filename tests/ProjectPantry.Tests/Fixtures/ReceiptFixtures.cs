using System.Text.Json;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>
/// Realistic receipt text in the ticket's <c>{ "rawText": [...] }</c> shape, copied to the test
/// output folder. Expected classifications live in the tests, so the files stay in contract shape.
/// </summary>
public static class ReceiptFixtures
{
    public const string WalmartGrocery = "walmart_grocery";
    public const string KrogerProduce = "kroger_produce";
    public const string CostcoBulk = "costco_bulk";
    public const string TargetMixed = "target_mixed";
    public const string NoisyAldi = "noisy_aldi";

    public static TheoryData<string> All => new()
    {
        WalmartGrocery, KrogerProduce, CostcoBulk, TargetMixed, NoisyAldi
    };

    public static string ReadJson(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Receipts", name + ".json"));

    public static RawTextPayload Load(string name)
        => JsonSerializer.Deserialize<RawTextPayload>(ReadJson(name))
           ?? throw new InvalidOperationException($"Fixture {name} is empty.");

    public static ReceiptOcrResult LoadOcr(string name, Guid? receiptId = null)
        => Load(name).ToOcrResult(receiptId ?? Guid.NewGuid());
}
