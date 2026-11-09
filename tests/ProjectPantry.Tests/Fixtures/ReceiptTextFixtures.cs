namespace ProjectPantry.Tests.Fixtures;

/// <summary>
/// Raw OCR text receipts for the ingestion pipeline (<c>Fixtures/Receipts/Text/*.txt</c>), copied to the
/// test output folder. Expected results live in the tests.
/// </summary>
public static class ReceiptTextFixtures
{
    /// <summary>Weighted bananas, PLU code, ALDI F/T tax letters, a non-food item, card and change lines.</summary>
    public const string AldiWeekly = "aldi_weekly";
    /// <summary>BNLS CHKN BRST by weight, department headers, Kroger savings and a digital coupon, fuel points.</summary>
    public const string KrogerMeatProduce = "kroger_meat_produce";
    /// <summary>"2 @ 3.49" multi-buy detail lines carrying the price, a soda, a coupon and a masked card.</summary>
    public const string KrogerMultiBuy = "kroger_multi_buy";
    /// <summary>12-digit UPCs, N/X flags, GV abbreviations, a duplicate chicken line, "1 lb /0.59" weight.</summary>
    public const string WalmartSupercenter = "walmart_supercenter";
    /// <summary>A price on its own line, weighed onions, non-food wipes, survey footer.</summary>
    public const string WalmartNeighborhood = "walmart_neighborhood";
    /// <summary>OCR noise (MlLK, BROCC0LI), duplicate lines, separators, an unknown product, lower-case text.</summary>
    public const string AldiNoisyOcr = "aldi_noisy_ocr";

    public static TheoryData<string> All => new()
    {
        AldiWeekly, KrogerMeatProduce, KrogerMultiBuy, WalmartSupercenter, WalmartNeighborhood, AldiNoisyOcr
    };

    public static string Read(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Receipts", "Text", name + ".txt"));
}
