namespace ProjectPantry.Core.Services;

/// <summary>
/// A model Settings offers. <paramref name="Effort"/> is the value to send as the provider's effort
/// parameter, or null where the model has none. <paramref name="HasServerSideFallback"/> says whether
/// Anthropic's <c>fallbacks</c> parameter does anything on this model.
/// </summary>
public sealed record AiModelOption(
    string Id,
    string DisplayName,
    string? Effort = null,
    bool HasServerSideFallback = false)
{
    /// <summary>What the Settings ComboBox shows for this item.</summary>
    public override string ToString() => DisplayName;
}

/// <summary>
/// The models Settings offers for each provider, cheapest first. Users pay with their own keys, so the
/// cheapest is the default. <c>docs/sprint3/recipe-generation-contract.md</c> records what the providers'
/// docs say about each one.
/// </summary>
public static class AiModelCatalog
{
    /// <summary>Recipes are a simple task; low effort keeps the reply fast and cheap.</summary>
    private const string LowEffort = "low";

    private static readonly Dictionary<string, AiModelOption[]> Models = new()
    {
        [AiProviderNames.Anthropic] =
        [
            new("claude-haiku-5-5", "Claude Haiku 5.5 (lowest cost)", LowEffort),
            new("claude-sonnet-5-5", "Claude Sonnet 5.5 (higher cost)", LowEffort, HasServerSideFallback: true),
            new("claude-opus-5-5", "Claude Opus 5.5 (highest cost)", LowEffort, HasServerSideFallback: true)
        ],
        [AiProviderNames.OpenAi] =
        [
            new("gpt-6-luna", "GPT-6 Luna (lowest cost)", LowEffort),
            new("gpt-6.1-terra", "GPT-6.1 Terra (higher cost)", LowEffort),
            new("gpt-6.1-sol", "GPT-6.1 Sol (highest cost)", LowEffort)
        ],

        // Gemini has no effort parameter. Its nearest setting, thinkingLevel, stays at each model's default.
        [AiProviderNames.Gemini] =
        [
            new("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite (lowest cost)"),
            new("gemini-3.6-flash", "Gemini 3.6 Flash (higher cost)")
        ],
        [AiProviderNames.LmStudio] =
        [
            new("local-model", "local-model (enter the LM Studio model ID)")
        ]
    };

    public static IReadOnlyCollection<string> Providers => Models.Keys;

    /// <summary>The models for a provider, or none if Settings doesn't offer that provider.</summary>
    public static IReadOnlyList<AiModelOption> ForProvider(string? provider) =>
        provider is not null && Models.TryGetValue(provider, out var models) ? models : [];

    /// <summary>
    /// The saved model, or the provider's default if nothing is saved or that model is no longer offered.
    /// Null only for a provider Settings doesn't offer.
    /// </summary>
    public static AiModelOption? Resolve(string? provider, string? savedModelId)
    {
        var models = ForProvider(provider);
        if (provider == AiProviderNames.LmStudio && !string.IsNullOrWhiteSpace(savedModelId))
            return new AiModelOption(savedModelId.Trim(), savedModelId.Trim());
        return models.FirstOrDefault(model => model.Id == savedModelId) ?? models.FirstOrDefault();
    }

    /// <summary>The UserSettings key for a provider's chosen model. A model ID isn't a secret, unlike the key.</summary>
    public static string SettingKey(string provider) => $"AiModel.{provider}";
}
