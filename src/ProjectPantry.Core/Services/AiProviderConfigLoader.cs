using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Recipes;

namespace ProjectPantry.Core.Services;

/// <summary>The provider, its key and the model to ask for. ToString never prints the key.</summary>
public sealed record AiProviderConfig(string Provider, string ApiKey, AiModelOption Model, string? BaseUrl = null)
{
    public override string ToString() => $"AiProviderConfig {{ Provider = {Provider}, Model = {Model.Id} }}";
}

/// <summary>Either a usable <see cref="Config"/>, or the failure to report instead of calling a provider.</summary>
public sealed record AiProviderConfigResult(
    AiProviderConfig? Config,
    RecipeGenerationFailure? Failure = null,
    string? Message = null);

/// <summary>AI-02: reads the provider and model chosen in Settings and the saved key, and checks the key's format.</summary>
public interface IAiProviderConfigLoader
{
    Task<AiProviderConfigResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>The same for a named provider, for a feature tied to one whichever is chosen in Settings.</summary>
    Task<AiProviderConfigResult> LoadAsync(string provider, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IAiProviderConfigLoader"/>
public sealed class AiProviderConfigLoader(
    IUserSettingsRepository settingsRepository,
    IApiKeyStorageService apiKeyStorage,
    ILogger<AiProviderConfigLoader> logger)
    : IAiProviderConfigLoader
{
    public async Task<AiProviderConfigResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        string provider;

        try
        {
            var saved = await settingsRepository.GetAsync(AiProviderNames.SettingKey, cancellationToken);
            provider = string.IsNullOrWhiteSpace(saved) ? AiProviderNames.Default : saved.Trim();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Unreadable(ex);
        }

        return await LoadAsync(provider, cancellationToken);
    }

    public async Task<AiProviderConfigResult> LoadAsync(string provider, CancellationToken cancellationToken = default)
    {
        AiModelOption? model;
        string? apiKey;
        string? baseUrl = null;

        try
        {
            var savedModel = await settingsRepository.GetAsync(AiModelCatalog.SettingKey(provider), cancellationToken);
            model = AiModelCatalog.Resolve(provider, savedModel);
            if (model is null)
            {
                return Missing($"{provider} isn't a supported AI provider. Choose a provider in Settings.");
            }

            apiKey = await apiKeyStorage.GetApiKeyAsync(provider, cancellationToken);

            if (AiEndpointSettings.SupportsCustomBaseUrl(provider))
            {
                var savedBaseUrl = await settingsRepository.GetAsync(AiEndpointSettings.SettingKey(provider), cancellationToken);
                if (!AiEndpointSettings.TryNormalize(provider, savedBaseUrl, out baseUrl, out var endpointMessage))
                {
                    return new AiProviderConfigResult(
                        null,
                        RecipeGenerationFailure.Network,
                        $"The saved {provider} endpoint is invalid: {endpointMessage}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Unreadable(ex);
        }

        if (string.IsNullOrWhiteSpace(apiKey) && provider != AiProviderNames.LmStudio)
        {
            return Missing($"Add your {provider} API key in Settings to generate recipes.");
        }

        apiKey ??= string.Empty;
        if (!string.IsNullOrWhiteSpace(apiKey) && !ApiKeyFormatValidator.IsValid(provider, apiKey, out var message))
        {
            return new AiProviderConfigResult(
                null,
                RecipeGenerationFailure.InvalidApiKey,
                $"Your saved {provider} API key doesn't look right: {message} Update it in Settings.");
        }

        return new AiProviderConfigResult(new AiProviderConfig(provider, apiKey.Trim(), model, baseUrl));
    }

    private AiProviderConfigResult Unreadable(Exception exception)
    {
        // Exception type only: a storage error message could in theory echo what it was reading.
        logger.LogError("Could not read AI settings ({ExceptionType})", exception.GetType().Name);
        return Missing("Your AI settings couldn't be read. Open Settings and save your API key again.");
    }

    private static AiProviderConfigResult Missing(string message) =>
        new(null, RecipeGenerationFailure.MissingApiKey, message);
}
