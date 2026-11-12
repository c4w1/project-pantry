using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>The provider and key to call it with. ToString never prints the key.</summary>
public sealed record AiProviderConfig(string Provider, string ApiKey)
{
    public override string ToString() => $"AiProviderConfig {{ Provider = {Provider} }}";
}

/// <summary>Either a usable <see cref="Config"/>, or the failure to report instead of calling a provider.</summary>
public sealed record AiProviderConfigResult(
    AiProviderConfig? Config,
    RecipeGenerationFailure? Failure = null,
    string? Message = null);

/// <summary>AI-02: reads the provider chosen in Settings and its saved key, and checks the key's format.</summary>
public interface IAiProviderConfigLoader
{
    Task<AiProviderConfigResult> LoadAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IAiProviderConfigLoader"/>
public sealed class AiProviderConfigLoader(
    IUserSettingsRepository settingsRepository,
    IApiKeyStorageService apiKeyStorage,
    ILogger<AiProviderConfigLoader> logger)
    : IAiProviderConfigLoader
{
    private static readonly string[] SupportedProviders =
        [AiProviderNames.Anthropic, AiProviderNames.OpenAi, AiProviderNames.Gemini];

    public async Task<AiProviderConfigResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        string provider;
        string? apiKey;

        try
        {
            var saved = await settingsRepository.GetAsync(AiProviderNames.SettingKey, cancellationToken);
            provider = string.IsNullOrWhiteSpace(saved) ? AiProviderNames.Default : saved.Trim();

            if (!SupportedProviders.Contains(provider, StringComparer.Ordinal))
            {
                return Missing($"{provider} isn't a supported AI provider. Choose a provider in Settings.");
            }

            apiKey = apiKeyStorage.GetApiKey(provider);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Exception type only: a storage error message could in theory echo what it was reading.
            logger.LogError("Could not read AI settings ({ExceptionType})", ex.GetType().Name);
            return Missing("Your AI settings couldn't be read. Open Settings and save your API key again.");
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Missing($"Add your {provider} API key in Settings to generate recipes.");
        }

        if (!ApiKeyFormatValidator.IsValid(provider, apiKey, out var message))
        {
            return new AiProviderConfigResult(
                null,
                RecipeGenerationFailure.InvalidApiKey,
                $"Your saved {provider} API key doesn't look right: {message} Update it in Settings.");
        }

        return new AiProviderConfigResult(new AiProviderConfig(provider, apiKey.Trim()));
    }

    private static AiProviderConfigResult Missing(string message) =>
        new(null, RecipeGenerationFailure.MissingApiKey, message);
}
