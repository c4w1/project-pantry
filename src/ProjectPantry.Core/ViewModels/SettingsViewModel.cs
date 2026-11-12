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
    private const string AiProviderKey = "AiProvider";

    private readonly IUserSettingsRepository _settingsRepository;
    private readonly IApiKeyStorageService _apiKeyStorageService;
    private readonly IAiConnectionService _aiConnectionService;
    private readonly ILogger<SettingsViewModel> _logger;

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
    }

    [ObservableProperty]
    public partial string SelectedAiProvider { get; set; } = "Anthropic";

    [ObservableProperty]
    public partial string ApiKey { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ConnectionStatus { get; set; } = "Not configured";

    /// <summary>
    /// Raised once per Test Connection, after IsBusy clears, so the page can
    /// show the outcome in a dialog. Core stays free of WinUI dialog types.
    /// </summary>
    public event EventHandler<ConnectionTestFeedback>? ConnectionTested;

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;

            var savedProvider =
                await _settingsRepository.GetAsync(AiProviderKey);

            if (!string.IsNullOrWhiteSpace(savedProvider))
            {
                SelectedAiProvider = savedProvider;
            }

            LoadApiKeyForSelectedProvider();

            StatusMessage = string.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not load application settings");
            StatusMessage =
                "Settings couldn't be loaded. Leave this page and reopen Settings to try again.";
        }
        finally
        {
            IsBusy = false;
        }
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
                var failureMessage =
                    $"{result.Message} Check your internet connection, selected provider, and API key, then select Test Connection to try again.";
                StatusMessage = failureMessage;
                feedback = new(false, FailedTitle, failureMessage);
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

    private static bool IsApiKeyFormatValid(
        string provider,
        string apiKey,
        out string message)
    {
        var trimmedKey = apiKey.Trim();

        if (trimmedKey.Length < 10)
        {
            message =
                "The API key appears to be too short.";
            return false;
        }

        if (trimmedKey.Contains(' ') ||
            trimmedKey.Contains('\t') ||
            trimmedKey.Contains('\n') ||
            trimmedKey.Contains('\r'))
        {
            message =
                "API keys cannot contain whitespace.";
            return false;
        }

        switch (provider)
        {
            case "Anthropic":
                if (!trimmedKey.StartsWith(
                        "sk-ant-",
                        StringComparison.Ordinal))
                {
                    message =
                        "Anthropic API keys should begin with 'sk-ant-'.";
                    return false;
                }

                break;

            case "OpenAI":
                if (!trimmedKey.StartsWith(
                        "sk-",
                        StringComparison.Ordinal))
                {
                    message =
                        "The OpenAI API key does not appear to use the expected key format.";
                    return false;
                }

                break;

            case "Google Gemini":
                // Gemini now supports multiple API-key types,
                // so avoid enforcing a specific prefix.
                break;

            default:
                message =
                    $"Unsupported AI provider: {provider}";
                return false;
        }

        message = string.Empty;
        return true;
    }
}