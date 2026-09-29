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

    public SettingsViewModel(
        IUserSettingsRepository settingsRepository,
        IApiKeyStorageService apiKeyStorageService)
    {
        _settingsRepository = settingsRepository;
        _apiKeyStorageService = apiKeyStorageService;
        Title = "Settings";
    }

    [ObservableProperty]
    public partial string SelectedAiProvider { get; set; } = "Anthropic";

    [ObservableProperty]
    public partial string ApiKey { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public void LoadApiKeyForSelectedProvider()
    {
        ApiKey = _apiKeyStorageService.GetApiKey(SelectedAiProvider)
            ?? string.Empty;

        StatusMessage = string.Empty;
    }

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

    [RelayCommand]
    public async Task SaveAsync()
    {
        try
        {
            IsBusy = true;

            await _settingsRepository.SetAsync(
                AiProviderKey,
                SelectedAiProvider);

            if (!string.IsNullOrWhiteSpace(ApiKey))
            {
                _apiKeyStorageService.SaveApiKey(
                    SelectedAiProvider,
                    ApiKey);
            }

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
}