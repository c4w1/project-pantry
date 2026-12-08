using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private const string AiProviderKey = AiProviderNames.SettingKey;
    public const string ThemeSettingKey = "Theme";
    public const string ThemeSystem = "System";
    public const string ThemeLight = "Light";
    public const string ThemeDark = "Dark";

    private readonly IUserSettingsRepository _settingsRepository;
    private readonly IApiKeyStorageService _apiKeyStorageService;
    private readonly IAiConnectionService _aiConnectionService;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly Dictionary<string, string?> _savedModels = [];

    public SettingsViewModel(
        IUserSettingsRepository settingsRepository,
        IApiKeyStorageService apiKeyStorageService,
        IAiConnectionService aiConnectionService,
        ILogger<SettingsViewModel> logger)
    {
        _settingsRepository = settingsRepository;
        _apiKeyStorageService = apiKeyStorageService;
        _aiConnectionService = aiConnectionService;
        _logger = logger;

        Title = "Settings";
        ShowModelsForSelectedProvider();
    }

    [ObservableProperty]
    public partial string SelectedAiProvider { get; set; } = AiProviderNames.Default;

    [ObservableProperty]
    public partial string BaseUrl { get; set; } = string.Empty;

    public bool IsCustomEndpointProvider => AiEndpointSettings.SupportsCustomBaseUrl(SelectedAiProvider);
    public bool IsLmStudioProvider => SelectedAiProvider == AiProviderNames.LmStudio;
    public bool IsHostedProvider => !IsLmStudioProvider;
    public bool IsLocalApiKeyOptional => IsLmStudioProvider;

    [ObservableProperty]
    public partial string SelectedTheme { get; set; } = ThemeSystem;

    /// <summary>The models the selected provider offers.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AiModelOption> AvailableModels { get; set; } = [];

    [ObservableProperty]
    public partial AiModelOption? SelectedAiModel { get; set; }

    [ObservableProperty]
    public partial string LocalModelId { get; set; } = "local-model";

    [ObservableProperty]
    public partial string ApiKey { get; set; } = string.Empty;

    /// <summary>Sends receipt photos to Anthropic instead of reading them on this PC. Off until turned on.</summary>
    [ObservableProperty]
    public partial bool ReadReceiptsWithAi { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConnectionStatus { get; set; } = "Not configured";

    /// <summary>
    /// Raised once per Test Connection, after IsBusy clears, so the page can
    /// show the outcome in a dialog. Core stays free of WinUI dialog types.
    /// </summary>
    public event EventHandler<ConnectionTestFeedback>? ConnectionTested;

    partial void OnSelectedAiProviderChanged(string value)
    {
        ShowModelsForSelectedProvider();
        OnPropertyChanged(nameof(IsCustomEndpointProvider));
        OnPropertyChanged(nameof(IsLmStudioProvider));
        OnPropertyChanged(nameof(IsHostedProvider));
        OnPropertyChanged(nameof(IsLocalApiKeyOptional));
    }

    private void ShowModelsForSelectedProvider()
    {
        // The list goes first: replacing it makes the ComboBox clear its selection, and the two-way
        // binding copies that back here. A ComboBox with no match can also send a null provider.
        AvailableModels = AiModelCatalog.ForProvider(SelectedAiProvider);
        SelectedAiModel = AiModelCatalog.Resolve(
            SelectedAiProvider,
            _savedModels.GetValueOrDefault(SelectedAiProvider ?? string.Empty));
        if (SelectedAiProvider == AiProviderNames.LmStudio)
            LocalModelId = SelectedAiModel?.Id ?? "local-model";
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;

            foreach (var provider in AiModelCatalog.Providers)
            {
                _savedModels[provider] =
                    await _settingsRepository.GetAsync(AiModelCatalog.SettingKey(provider));
            }

            var savedProvider =
                await _settingsRepository.GetAsync(AiProviderKey);

            if (!string.IsNullOrWhiteSpace(savedProvider))
            {
                SelectedAiProvider = savedProvider;
            }

            var savedTheme = await _settingsRepository.GetAsync(ThemeSettingKey);
            if (savedTheme is null || IsSupportedThemePreference(savedTheme))
            {
                SelectedTheme = savedTheme ?? ThemeSystem;
            }
            else
            {
                _logger.LogWarning("Unsupported saved theme preference {ThemePreference}; using system theme", savedTheme);
                SelectedTheme = ThemeSystem;
            }

            ReadReceiptsWithAi = AiReceiptOcrProcessor.IsTurnedOn(
                await _settingsRepository.GetAsync(AiReceiptOcrProcessor.SettingKey));

            // Even if the provider didn't change, its saved model has only just arrived.
            ShowModelsForSelectedProvider();
            await LoadApiKeyForSelectedProviderAsync();
        }
        catch (Exception ex)
        {
            ReportLoadFailure(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Logs a failure loading this page and shows it. Also used by the page's async void handler.</summary>
    public void ReportLoadFailure(Exception exception)
    {
        _logger.LogError(exception, "Could not load settings");
        StatusMessage = "Your settings couldn't be loaded. Leave this page and come back to try again.";
    }

    public async Task LoadApiKeyForSelectedProviderAsync()
    {
        string? endpointStatus = null;
        if (AiEndpointSettings.SupportsCustomBaseUrl(SelectedAiProvider))
        {
            try
            {
                var savedBaseUrl = await _settingsRepository.GetAsync(AiEndpointSettings.SettingKey(SelectedAiProvider));
                if (AiEndpointSettings.TryNormalize(SelectedAiProvider, savedBaseUrl, out var normalized, out var message))
                    BaseUrl = normalized!;
                else
                {
                    BaseUrl = savedBaseUrl ?? string.Empty;
                    endpointStatus = message;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not read the saved {Provider} endpoint", SelectedAiProvider);
                endpointStatus = "The saved endpoint couldn't be read. Enter it again and save settings.";
            }
        }
        else
        {
            BaseUrl = string.Empty;
        }

        try
        {
            ApiKey = await _apiKeyStorageService.GetApiKeyAsync(SelectedAiProvider)
                ?? string.Empty;
        }
        catch (Exception ex)
        {
            // The key may well still be saved, so don't call it "Not configured". The page also
            // calls this from a selection handler, where an exception would end the app.
            _logger.LogError(ex, "Could not read the saved {Provider} API key", SelectedAiProvider);
            ApiKey = string.Empty;
            ConnectionStatus = "Unavailable";
            StatusMessage = $"Your saved {SelectedAiProvider} API key couldn't be read from Windows. Restart the app, or enter the key again and save.";
            return;
        }

        ConnectionStatus = string.IsNullOrWhiteSpace(ApiKey)
            ? IsLmStudioProvider ? "Key optional" : "Not configured"
            : "Configured";

        StatusMessage = endpointStatus ?? string.Empty;
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        try
        {
            IsBusy = true;

            if (!AiEndpointSettings.TryNormalize(SelectedAiProvider, BaseUrl, out var normalizedBaseUrl, out var endpointMessage))
            {
                StatusMessage = endpointMessage;
                return;
            }

            // Validate before writing anything, so a rejected key
            // doesn't leave the provider choice half-saved.
            if (!string.IsNullOrWhiteSpace(ApiKey) &&
                !IsApiKeyFormatValid(
                    SelectedAiProvider,
                    ApiKey,
                    out var validationMessage))
            {
                ConnectionStatus = "Invalid key";
                StatusMessage = validationMessage;
                return;
            }

            if (!IsSupportedThemePreference(SelectedTheme))
            {
                StatusMessage = "Choose System, Light, or Dark for the app theme.";
                return;
            }

            if (IsLmStudioProvider && string.IsNullOrWhiteSpace(LocalModelId))
            {
                StatusMessage = "Enter the model ID shown by LM Studio.";
                return;
            }

            await _settingsRepository.SetAsync(
                AiProviderKey,
                SelectedAiProvider);

            if (AiEndpointSettings.SupportsCustomBaseUrl(SelectedAiProvider))
            {
                await _settingsRepository.SetAsync(
                    AiEndpointSettings.SettingKey(SelectedAiProvider),
                    normalizedBaseUrl!);
            }

            await _settingsRepository.SetAsync(
                ThemeSettingKey,
                SelectedTheme);

            if (IsLmStudioProvider)
                SelectedAiModel = new AiModelOption(LocalModelId.Trim(), LocalModelId.Trim());

            if (SelectedAiModel is { } model)
            {
                await _settingsRepository.SetAsync(
                    AiModelCatalog.SettingKey(SelectedAiProvider),
                    model.Id);

                _savedModels[SelectedAiProvider] = model.Id;
            }

            await _settingsRepository.SetAsync(
                AiReceiptOcrProcessor.SettingKey,
                AiReceiptOcrProcessor.ToSavedValue(ReadReceiptsWithAi));

            if (string.IsNullOrWhiteSpace(ApiKey))
            {
                await _apiKeyStorageService.DeleteApiKeyAsync(
                    SelectedAiProvider);

                ConnectionStatus = IsLmStudioProvider ? "Key optional" : "Not configured";
                StatusMessage = IsLmStudioProvider
                    ? "Settings saved. No LM Studio API key is stored; a key is optional."
                    : "Settings saved. Stored API key removed.";

                return;
            }

            ApiKey = ApiKey.Trim();

            await _apiKeyStorageService.SaveApiKeyAsync(
                SelectedAiProvider,
                ApiKey);

            ConnectionStatus = "Configured";
            StatusMessage = "Settings saved.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not save application settings for provider {Provider}", SelectedAiProvider);
            StatusMessage =
                "Settings couldn't be saved. Check the selected provider and API key, then select Save Settings to try again.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task TestConnectionAsync()
    {
        const string NotTestedTitle = "Connection not tested";
        const string FailedTitle = "Connection failed";

        ConnectionTestFeedback? feedback = null;

        try
        {
            IsBusy = true;
            StatusMessage = string.Empty;

            var localProvider = IsLmStudioProvider;
            if (string.IsNullOrWhiteSpace(ApiKey) && !localProvider)
            {
                ConnectionStatus = "Not configured";
                StatusMessage =
                    "Enter an API key before testing.";

                feedback = new(false, NotTestedTitle, StatusMessage);
                return;
            }

            if (!string.IsNullOrWhiteSpace(ApiKey) && !IsApiKeyFormatValid(
                    SelectedAiProvider,
                    ApiKey,
                    out var validationMessage))
            {
                ConnectionStatus = "Invalid key";
                StatusMessage = validationMessage;
                feedback = new(false, NotTestedTitle, StatusMessage);
                return;
            }

            if (!AiEndpointSettings.TryNormalize(SelectedAiProvider, BaseUrl, out var normalizedBaseUrl, out var endpointMessage))
            {
                ConnectionStatus = "Invalid endpoint";
                StatusMessage = endpointMessage;
                feedback = new(false, NotTestedTitle, endpointMessage);
                return;
            }

            ConnectionStatus = "Testing...";

            var testedKey = ApiKey.Trim();
            var result =
                await _aiConnectionService.TestConnectionAsync(
                    SelectedAiProvider,
                    testedKey,
                    normalizedBaseUrl);

            ConnectionStatus = result.Success
                ? "Connected"
                : "Error";

            StatusMessage = result.Message;

            if (!result.Success)
            {
                var failureMessage =
                    $"{result.Message} Check your internet connection, selected provider, and API key, then select Test Connection to try again.";
                StatusMessage = failureMessage;
                feedback = new(false, FailedTitle, failureMessage);
            }
            else if (await IsSavedKeyAsync(testedKey) is not bool isSaved)
            {
                // The test itself passed; only the check against the saved key failed.
                feedback = new(
                    true,
                    "Connection successful",
                    $"{result.Message}\n\nWindows couldn't say whether this key is saved. Click Save Settings to keep it.");
            }
            else if (isSaved)
            {
                feedback = new(true, "Connection successful", result.Message);
            }
            else
            {
                // A tested key is easy to mistake for a kept one; it isn't
                // stored until Save, and leaving the page discards it.
                feedback = new(
                    true,
                    "Connection successful",
                    $"{result.Message}\n\nThis key isn't saved yet. Click Save Settings to keep it.");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Connection test failed for provider {Provider}", SelectedAiProvider);
            ConnectionStatus = "Error";

            StatusMessage =
                "The connection test failed. Check your internet connection, selected provider, and API key, then select Test Connection to try again.";

            feedback = new(false, FailedTitle, StatusMessage);
        }
        finally
        {
            IsBusy = false;

            if (feedback is not null)
                ConnectionTested?.Invoke(this, feedback);
        }
    }

    /// <summary>Whether <paramref name="key"/> is the saved key for the selected provider; null if the store couldn't be read.</summary>
    private async Task<bool?> IsSavedKeyAsync(string key)
    {
        try
        {
            var savedKey = await _apiKeyStorageService.GetApiKeyAsync(SelectedAiProvider);
            return string.IsNullOrWhiteSpace(key)
                ? string.IsNullOrWhiteSpace(savedKey)
                : savedKey == key;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not read the saved {Provider} API key", SelectedAiProvider);
            return null;
        }
    }

    private static bool IsApiKeyFormatValid(
        string provider,
        string apiKey,
        out string message)
        => ApiKeyFormatValidator.IsValid(provider, apiKey, out message);

    public static bool IsSupportedThemePreference(string? preference)
        => preference is ThemeSystem or ThemeLight or ThemeDark;
}
