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

    /// <summary>The models the selected provider offers.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AiModelOption> AvailableModels { get; set; } = [];

    [ObservableProperty]
    public partial AiModelOption? SelectedAiModel { get; set; }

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

    partial void OnSelectedAiProviderChanged(string value) => ShowModelsForSelectedProvider();

    private void ShowModelsForSelectedProvider()
    {
        // The list goes first: replacing it makes the ComboBox clear its selection, and the two-way
        // binding copies that back here. A ComboBox with no match can also send a null provider.
        AvailableModels = AiModelCatalog.ForProvider(SelectedAiProvider);
        SelectedAiModel = AiModelCatalog.Resolve(
            SelectedAiProvider,
            _savedModels.GetValueOrDefault(SelectedAiProvider ?? string.Empty));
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

            ReadReceiptsWithAi = AiReceiptOcrProcessor.IsTurnedOn(
                await _settingsRepository.GetAsync(AiReceiptOcrProcessor.SettingKey));

            // Even if the provider didn't change, its saved model has only just arrived.
            ShowModelsForSelectedProvider();
            LoadApiKeyForSelectedProvider();

            StatusMessage = string.Empty;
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

    public void LoadApiKeyForSelectedProvider()
    {
        ApiKey = _apiKeyStorageService.GetApiKey(SelectedAiProvider)
            ?? string.Empty;

        ConnectionStatus = string.IsNullOrWhiteSpace(ApiKey)
            ? "Not configured"
            : "Configured";

        StatusMessage = string.Empty;
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        try
        {
            IsBusy = true;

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

            await _settingsRepository.SetAsync(
                AiProviderKey,
                SelectedAiProvider);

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
                _apiKeyStorageService.DeleteApiKey(
                    SelectedAiProvider);

                ConnectionStatus = "Not configured";
                StatusMessage =
                    "Settings saved. Stored API key removed.";

                return;
            }

            ApiKey = ApiKey.Trim();

            _apiKeyStorageService.SaveApiKey(
                SelectedAiProvider,
                ApiKey);

            ConnectionStatus = "Configured";
            StatusMessage = "Settings saved.";
        }
        catch (Exception ex)
        {
            StatusMessage =
                $"Failed to save settings: {ex.Message}";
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

            if (string.IsNullOrWhiteSpace(ApiKey))
            {
                ConnectionStatus = "Not configured";
                StatusMessage =
                    "Enter an API key before testing.";

                feedback = new(false, NotTestedTitle, StatusMessage);
                return;
            }

            if (!IsApiKeyFormatValid(
                    SelectedAiProvider,
                    ApiKey,
                    out var validationMessage))
            {
                ConnectionStatus = "Invalid key";
                StatusMessage = validationMessage;
                feedback = new(false, NotTestedTitle, StatusMessage);
                return;
            }

            ConnectionStatus = "Testing...";

            var testedKey = ApiKey.Trim();
            var result =
                await _aiConnectionService.TestConnectionAsync(
                    SelectedAiProvider,
                    testedKey);

            ConnectionStatus = result.Success
                ? "Connected"
                : "Error";

            StatusMessage = result.Message;

            if (!result.Success)
            {
                feedback = new(false, FailedTitle, result.Message);
            }
            else if (_apiKeyStorageService.GetApiKey(SelectedAiProvider) == testedKey)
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
            ConnectionStatus = "Error";

            StatusMessage =
                $"Connection test failed: {ex.Message}";

            feedback = new(false, FailedTitle, StatusMessage);
        }
        finally
        {
            IsBusy = false;

            if (feedback is not null)
                ConnectionTested?.Invoke(this, feedback);
        }
    }

    private static bool IsApiKeyFormatValid(
        string provider,
        string apiKey,
        out string message)
        => ApiKeyFormatValidator.IsValid(provider, apiKey, out message);
}