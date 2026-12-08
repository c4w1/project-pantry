namespace ProjectPantry.Core.Services;

/// <summary>The AI providers Settings offers. Each name identifies its separately encrypted key.</summary>
public static class AiProviderNames
{
    public const string Anthropic = "Anthropic";
    public const string OpenAi = "OpenAI";
    public const string Gemini = "Google Gemini";
    public const string LmStudio = "LM Studio";

    /// <summary>UserSettings key holding the selected provider (SET-01).</summary>
    public const string SettingKey = "AiProvider";

    /// <summary>Used when no provider has been saved; matches the Settings page default.</summary>
    public const string Default = Anthropic;
}

/// <summary>
/// Offline sanity check of an API key's shape, shared by the Settings page and recipe generation.
/// It catches typos and pasted whitespace; only the provider can say whether a key actually works.
/// </summary>
public static class ApiKeyFormatValidator
{
    public static bool IsValid(string provider, string apiKey, out string message)
    {
        var trimmedKey = apiKey.Trim();

        if (provider == AiProviderNames.LmStudio && trimmedKey.Length == 0)
        {
            message = string.Empty;
            return true;
        }

        if (provider != AiProviderNames.LmStudio && trimmedKey.Length < 10)
        {
            message = "The API key appears to be too short.";
            return false;
        }

        if (trimmedKey.Contains(' ') ||
            trimmedKey.Contains('\t') ||
            trimmedKey.Contains('\n') ||
            trimmedKey.Contains('\r'))
        {
            message = "API keys cannot contain whitespace.";
            return false;
        }

        switch (provider)
        {
            case AiProviderNames.Anthropic:
                if (!trimmedKey.StartsWith("sk-ant-", StringComparison.Ordinal))
                {
                    message = "Anthropic API keys should begin with 'sk-ant-'.";
                    return false;
                }

                break;

            case AiProviderNames.OpenAi:
                if (!trimmedKey.StartsWith("sk-", StringComparison.Ordinal))
                {
                    message = "The OpenAI API key does not appear to use the expected key format.";
                    return false;
                }

                break;

            case AiProviderNames.Gemini:
                // Gemini now supports multiple API-key types,
                // so avoid enforcing a specific prefix.
                break;

            case AiProviderNames.LmStudio:
                // LM Studio keys are optional and, when enabled, may be any token.
                break;

            default:
                message = $"Unsupported AI provider: {provider}";
                return false;
        }

        message = string.Empty;
        return true;
    }
}
