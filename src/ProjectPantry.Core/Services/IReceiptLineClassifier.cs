using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Core.Services;

/// <summary>
/// Ingestion stage 3. Classifies the receipt lines that no alias resolved. <see cref="IReceiptIngestor"/>
/// calls it once per receipt with every unresolved line, never once per line.
///
/// Results are not trusted: <see cref="ReceiptClassificationValidator"/> pairs them to lines by
/// <see cref="ReceiptLineClassification.Raw"/>, so an implementation may return them in any order and may
/// leave out lines it cannot classify (those become Unresolved).
///
/// This is separate from <see cref="IIngredientClassifier"/>, which the rule-based UI-08 flow uses.
/// </summary>
public interface IReceiptLineClassifier
{
    /// <param name="lines">Distinct normalized receipt lines (<see cref="FilteredReceiptLine.NormalizedKey"/>).</param>
    /// <param name="knownIngredientNames">Existing pantry ingredient names, so the classifier can reuse them.</param>
    Task<IReadOnlyList<ReceiptLineClassification>> ClassifyAsync(
        IReadOnlyList<string> lines,
        IReadOnlyList<string> knownIngredientNames,
        CancellationToken cancellationToken = default);
}

// TODO(LLM): the real implementation (e.g. LlmReceiptLineClassifier) does not exist yet. Only the
// test fake (tests/.../Fixtures/FakeReceiptLineClassifier.cs) implements this interface. Requirements:
// - One request per call: every line plus the known ingredient names in a single prompt, asking for
//   structured output (JSON schema / tool call) with one object per line:
//   { raw, ingredientName, isFood, amount, unit, confidence }. Echo `raw` exactly.
// - Read the API key through IApiKeyStorageService (Windows PasswordVault) at call time. Never store
//   it in SQLite or settings, never log it, never put it in an exception message.
// - Log counts and timings only, never receipt text or the model's response (existing convention).
// - Honor the cancellation token and set a request timeout. On a transport or parse failure, return
//   an empty list (every line becomes Unresolved) rather than throwing, so a receipt still loads.
// - Keep it free of Microsoft.UI.* so it stays in Core; register it in App.xaml.cs together with
//   IReceiptIngestor, IAliasRepository and their dependencies (no DI registration exists yet).
