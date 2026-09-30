using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Core.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private const string AiProviderKey = "AiProvider";

    private readonly IUserSettingsRepository _settingsRepository;
    private readonly IApiKeyStorageService _apiKeyStorageService;
    private readonly IAiConnectionService _aiConnectionService;

    public SettingsViewModel(
        IUserSettingsRepository settingsRepository,
        IApiKeyStorageService apiKeyStorageService,
        IAiConnectionService aiConnectionService)
    {
        _settingsRepository = settingsRepository;
        _apiKeyStorageService = apiKeyStorageService;
        _aiConnectionService = aiConnectionService;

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
            StatusMessage =
                $"Failed to load settings: {ex.Message}";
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
        try
        {
            IsBusy = true;
            StatusMessage = string.Empty;

            if (string.IsNullOrWhiteSpace(ApiKey))
            {
                ConnectionStatus = "Not configured";
                StatusMessage =
                    "Enter an API key before testing.";

                return;
            }

            if (!IsApiKeyFormatValid(
                    SelectedAiProvider,
                    ApiKey,
                    out var validationMessage))
            {
                ConnectionStatus = "Invalid key";
                StatusMessage = validationMessage;
                return;
            }

            ConnectionStatus = "Testing...";

            var result =
                await _aiConnectionService.TestConnectionAsync(
                    SelectedAiProvider,
                    ApiKey.Trim());

            ConnectionStatus = result.Success
                ? "Connected"
                : "Error";

            StatusMessage = result.Message;
        }
        catch (Exception ex)
        {
            ConnectionStatus = "Error";

            StatusMessage =
                $"Connection test failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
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