namespace ProjectPantry.Tests.Fixtures;

/// <summary>
/// What the AI receipt reader's model could send back (<c>Fixtures/Receipts/AiReplies/*</c>), each based on a
/// text fixture. They are written by hand in the documented reply shape, not captured from the API, because
/// no real key may be used here. Replace them with real replies once someone has run the reader with a key.
/// </summary>
internal static class ReceiptAiReplies
{
    /// <summary>A clean read of walmart_supercenter, with its two quantity lines folded as the prompt asks.</summary>
    public const string WalmartSupercenter = "walmart_supercenter.json";
    /// <summary>The same read with the quantity lines left as objects of their own, one of them repeating its item's price.</summary>
    public const string WalmartSupercenterUnfolded = "walmart_supercenter_unfolded.json";
    /// <summary>kroger_multi_buy prints no subtotal line, so its subtotal is null, and two discounts are negative prices.</summary>
    public const string KrogerMultiBuy = "kroger_multi_buy.json";
    /// <summary>aldi_weekly with one price misread: the chicken's 8.97 as 6.97, so the prices add up to 19.96, not 21.96.</summary>
    public const string AldiWeeklyMisread = "aldi_weekly_misread.json";
    /// <summary>Valid JSON in the wrong shape.</summary>
    public const string MalformedWrongShape = "malformed_wrong_shape.json";
    /// <summary>Prose where the JSON should be.</summary>
    public const string MalformedNotJson = "malformed_not_json.txt";
    /// <summary>JSON that stops in the middle of a line, as a reply does at the token limit.</summary>
    public const string CutOff = "cut_off.txt";

    /// <summary>The reply text. Wrap it with <see cref="RecipeReplies.Anthropic"/> to make the API's response.</summary>
    public static string Read(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Receipts", "AiReplies", name));
}
