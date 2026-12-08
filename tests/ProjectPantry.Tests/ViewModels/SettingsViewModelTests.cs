using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models;
using ProjectPantry.Core.Services;
using ProjectPantry.Core.ViewModels;
using ProjectPantry.Tests.Data;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.ViewModels;

/// <summary>
/// TEST-04: the settings screen. The provider choice goes through the real UserSettings
/// table in a temp SQLite database; only the Windows-only encrypted key store and
/// the live provider call) are faked, since Core cannot reach them.
/// </summary>
public class SettingsViewModelTests
{
    private const string AnthropicKey = "sk-ant-test-0123456789";
    private const string OpenAiKey = "sk-test-0123456789";

    [Fact]
    public async Task LoadAsync_WithNothingSaved_DefaultsToAnthropic_NotConfigured()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());

        await vm.LoadAsync();

        Assert.Equal("Anthropic", vm.SelectedAiProvider);
        Assert.Equal(SettingsViewModel.ThemeSystem, vm.SelectedTheme);
        Assert.Equal(string.Empty, vm.ApiKey);
        Assert.Equal("Not configured", vm.ConnectionStatus);
        Assert.False(vm.IsBusy);
    }

    [Theory]
    [InlineData(SettingsViewModel.ThemeSystem)]
    [InlineData(SettingsViewModel.ThemeLight)]
    [InlineData(SettingsViewModel.ThemeDark)]
    public async Task SaveAsync_ThenLoadInNewViewModel_RestoresThemePreference(string theme)
    {
        using var test = await TestDatabase.CreateAsync();
        var first = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        first.SelectedTheme = theme;

        await first.SaveAsync();

        Assert.Equal(theme, await new UserSettingsRepository(test.Factory).GetAsync(SettingsViewModel.ThemeSettingKey));
        var second = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        await second.LoadAsync();

        Assert.Equal(theme, second.SelectedTheme);
    }

    [Fact]
    public async Task LoadAsync_WithUnsupportedSavedTheme_UsesSystemPreference()
    {
        using var test = await TestDatabase.CreateAsync();
        var settings = new UserSettingsRepository(test.Factory);
        await settings.SetAsync(SettingsViewModel.ThemeSettingKey, "Sepia");
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());

        await vm.LoadAsync();

        Assert.Equal(SettingsViewModel.ThemeSystem, vm.SelectedTheme);
    }

    [Fact]
    public async Task Reading_receipts_with_AI_is_off_until_it_is_turned_on()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());

        await vm.LoadAsync();

        Assert.False(vm.ReadReceiptsWithAi);
    }

    [Fact]
    public async Task The_receipt_toggle_is_kept_when_the_page_is_left_and_can_be_turned_off_again()
    {
        using var test = await TestDatabase.CreateAsync();
        var settings = new UserSettingsRepository(test.Factory);
        var first = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        first.ReadReceiptsWithAi = true;

        await first.SaveAsync();

        Assert.Equal("true", await settings.GetAsync(AiReceiptOcrProcessor.SettingKey));
        var second = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        await second.LoadAsync();
        Assert.True(second.ReadReceiptsWithAi);

        second.ReadReceiptsWithAi = false;
        await second.SaveAsync();

        Assert.Equal("false", await settings.GetAsync(AiReceiptOcrProcessor.SettingKey));
    }

    [Fact]
    public async Task The_receipt_toggle_saves_even_with_no_key_entered()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        vm.ReadReceiptsWithAi = true;
        vm.ApiKey = "   ";

        await vm.SaveAsync();

        Assert.Equal("true", await new UserSettingsRepository(test.Factory).GetAsync(AiReceiptOcrProcessor.SettingKey));
    }

    [Fact]
    public async Task A_rejected_key_leaves_the_receipt_toggle_unsaved()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        vm.ReadReceiptsWithAi = true;
        vm.ApiKey = "not-a-key";

        await vm.SaveAsync();

        Assert.Null(await new UserSettingsRepository(test.Factory).GetAsync(AiReceiptOcrProcessor.SettingKey));
    }

    [Theory]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("", false)]
    [InlineData("yes", false)]
    public void Only_the_saved_value_true_turns_it_on(string saved, bool turnedOn)
        => Assert.Equal(turnedOn, AiReceiptOcrProcessor.IsTurnedOn(saved));

    [Fact]
    public async Task SaveAsync_ThenLoadInNewViewModel_RestoresProviderAndItsKey()
    {
        // Mirrors leaving the Settings page and coming back: a fresh transient ViewModel.
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        var first = CreateViewModel(test, storage, new FakeAiConnectionService());
        first.SelectedAiProvider = "OpenAI";
        first.ApiKey = $"  {OpenAiKey}  ";

        await first.SaveAsync();

        Assert.Equal("Settings saved.", first.StatusMessage);
        Assert.Equal("Configured", first.ConnectionStatus);
        Assert.Equal(OpenAiKey, storage.Keys["OpenAI"]);
        Assert.Equal("OpenAI", await new UserSettingsRepository(test.Factory).GetAsync("AiProvider"));

        var second = CreateViewModel(test, storage, new FakeAiConnectionService());
        await second.LoadAsync();

        Assert.Equal("OpenAI", second.SelectedAiProvider);
        Assert.Equal(OpenAiKey, second.ApiKey);
        Assert.Equal("Configured", second.ConnectionStatus);
    }

    [Fact]
    public async Task SaveAsync_BlankKey_RemovesStoredKey()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        storage.Keys["Anthropic"] = AnthropicKey;
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        await vm.LoadAsync();

        vm.ApiKey = "   ";
        await vm.SaveAsync();

        Assert.False(storage.Keys.ContainsKey("Anthropic"));
        Assert.Equal("Not configured", vm.ConnectionStatus);
        Assert.Equal("Settings saved. Stored API key removed.", vm.StatusMessage);
    }

    [Fact]
    public async Task LoadAsync_WithNothingSaved_SelectsTheLowestCostModel()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());

        await vm.LoadAsync();

        Assert.Equal(AiModelCatalog.ForProvider("Anthropic"), vm.AvailableModels);
        Assert.Equal("claude-haiku-5-5", vm.SelectedAiModel!.Id);
    }

    [Fact]
    public void A_new_ViewModel_already_lists_the_default_providers_models()
    {
        // The ComboBox binds as soon as the page sets its DataContext, before LoadAsync has finished.
        var vm = new SettingsViewModel(
            new ThrowingSettingsRepository(new InvalidOperationException()), new FakeApiKeyStorage(),
            new FakeAiConnectionService(), NullLogger<SettingsViewModel>.Instance);

        Assert.NotEmpty(vm.AvailableModels);
        Assert.Equal("claude-haiku-5-5", vm.SelectedAiModel!.Id);
    }

    [Fact]
    public async Task SaveAsync_ThenLoadInNewViewModel_RestoresTheModel()
    {
        using var test = await TestDatabase.CreateAsync();
        var first = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        first.SelectedAiModel = ModelOf("Anthropic", "claude-opus-5-5");

        await first.SaveAsync();

        Assert.Equal(
            "claude-opus-5-5",
            await new UserSettingsRepository(test.Factory).GetAsync(AiModelCatalog.SettingKey("Anthropic")));

        var second = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        await second.LoadAsync();

        Assert.Equal("claude-opus-5-5", second.SelectedAiModel!.Id);
    }

    [Fact]
    public async Task Changing_provider_offers_that_providers_models_and_each_keeps_its_own_choice()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        await vm.LoadAsync();
        vm.SelectedAiModel = ModelOf("Anthropic", "claude-sonnet-5-5");
        await vm.SaveAsync();

        vm.SelectedAiProvider = "OpenAI";

        Assert.Equal(AiModelCatalog.ForProvider("OpenAI"), vm.AvailableModels);
        Assert.Equal("gpt-6-luna", vm.SelectedAiModel!.Id);

        vm.SelectedAiModel = ModelOf("OpenAI", "gpt-6.1-sol");
        await vm.SaveAsync();

        vm.SelectedAiProvider = "Anthropic";
        Assert.Equal("claude-sonnet-5-5", vm.SelectedAiModel!.Id);

        vm.SelectedAiProvider = "OpenAI";
        Assert.Equal("gpt-6.1-sol", vm.SelectedAiModel!.Id);
    }

    [Fact]
    public async Task Changing_provider_discards_an_unsaved_model_choice()
    {
        // The same as an unsaved API key, which a provider change also reloads from storage.
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        await vm.LoadAsync();
        vm.SelectedAiModel = ModelOf("Anthropic", "claude-opus-5-5");

        vm.SelectedAiProvider = "OpenAI";
        vm.SelectedAiProvider = "Anthropic";

        Assert.Equal("claude-haiku-5-5", vm.SelectedAiModel!.Id);
    }

    [Fact]
    public async Task LoadAsync_SavedModelNoLongerOffered_SelectsTheDefault()
    {
        using var test = await TestDatabase.CreateAsync();
        await new UserSettingsRepository(test.Factory).SetAsync(AiModelCatalog.SettingKey("OpenAI"), "gpt-5-mini");
        await new UserSettingsRepository(test.Factory).SetAsync("AiProvider", "OpenAI");
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());

        await vm.LoadAsync();

        Assert.Equal("gpt-6-luna", vm.SelectedAiModel!.Id);
    }

    [Fact]
    public async Task A_saved_provider_Settings_no_longer_offers_shows_no_models()
    {
        using var test = await TestDatabase.CreateAsync();
        await new UserSettingsRepository(test.Factory).SetAsync("AiProvider", "Mistral");
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());

        await vm.LoadAsync();
        await vm.SaveAsync();

        Assert.Empty(vm.AvailableModels);
        Assert.Null(vm.SelectedAiModel);
        Assert.Null(await new UserSettingsRepository(test.Factory).GetAsync(AiModelCatalog.SettingKey("Mistral")));
    }

    [Fact]
    public async Task A_ComboBox_clearing_the_provider_or_model_does_not_throw()
    {
        // Two-way bindings can push null back when a ComboBox has no matching item.
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());

        vm.SelectedAiModel = null;
        vm.SelectedAiProvider = null!;

        Assert.Empty(vm.AvailableModels);
        Assert.Null(vm.SelectedAiModel);
    }

    [Fact]
    public async Task SaveAsync_BlankKey_StillSavesTheModel()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        vm.SelectedAiModel = ModelOf("Anthropic", "claude-sonnet-5-5");

        await vm.SaveAsync();

        Assert.Equal(
            "claude-sonnet-5-5",
            await new UserSettingsRepository(test.Factory).GetAsync(AiModelCatalog.SettingKey("Anthropic")));
    }

    [Fact]
    public async Task SaveAsync_InvalidKey_DoesNotSaveTheModel()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        vm.SelectedAiModel = ModelOf("Anthropic", "claude-opus-5-5");
        vm.ApiKey = "short";

        await vm.SaveAsync();

        Assert.Null(await new UserSettingsRepository(test.Factory).GetAsync(AiModelCatalog.SettingKey("Anthropic")));
    }

    [Fact]
    public async Task SaveAsync_NeverPutsTheApiKeyInUserSettings()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        vm.ApiKey = AnthropicKey;

        await vm.SaveAsync();

        var saved = await new UserSettingsRepository(test.Factory).GetAllAsync();
        Assert.NotEmpty(saved);
        Assert.DoesNotContain(AnthropicKey, saved.Values);
    }

    [Theory]
    [InlineData("Anthropic", "short", "The API key appears to be too short.")]
    [InlineData("Anthropic", "sk-ant-has space", "API keys cannot contain whitespace.")]
    [InlineData("Anthropic", "sk-wrong-prefix-0123", "Anthropic API keys should begin with 'sk-ant-'.")]
    [InlineData("OpenAI", "pk-wrong-prefix-0123", "The OpenAI API key does not appear to use the expected key format.")]
    public async Task SaveAsync_InvalidKeyFormat_DoesNotStoreKey(string provider, string key, string expectedMessage)
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        vm.SelectedAiProvider = provider;
        vm.ApiKey = key;

        await vm.SaveAsync();

        Assert.Empty(storage.Keys);
        Assert.Equal("Invalid key", vm.ConnectionStatus);
        Assert.Equal(expectedMessage, vm.StatusMessage);
    }

    [Fact]
    public async Task SaveAsync_InvalidKey_DoesNotSaveProviderChange()
    {
        // TEST-05 regression: the provider used to be written before the key was validated.
        using var test = await TestDatabase.CreateAsync();
        var settings = new UserSettingsRepository(test.Factory);
        await settings.SetAsync("AiProvider", "Anthropic");
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        await vm.LoadAsync();

        vm.SelectedAiProvider = "OpenAI";
        vm.ApiKey = "pk-wrong-prefix-0123";
        await vm.SaveAsync();

        Assert.Equal("Invalid key", vm.ConnectionStatus);
        Assert.Equal("Anthropic", await settings.GetAsync("AiProvider"));
    }

    [Fact]
    public async Task SaveAsync_GeminiKey_IsNotPrefixChecked()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        vm.SelectedAiProvider = "Google Gemini";
        vm.ApiKey = "AIzaAnyShapeOfKey123";

        await vm.SaveAsync();

        Assert.Equal("AIzaAnyShapeOfKey123", storage.Keys["Google Gemini"]);
        Assert.Equal("Configured", vm.ConnectionStatus);
    }

    [Fact]
    public async Task SaveAsync_LmStudioPersistsEndpointAndModelWithoutAKey()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        var settings = new UserSettingsRepository(test.Factory);
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        vm.SelectedAiProvider = AiProviderNames.LmStudio;
        vm.BaseUrl = "http://localhost:1234/v1";
        vm.LocalModelId = "gemma-local-model";

        await vm.SaveAsync();

        Assert.Equal("http://localhost:1234/v1", await settings.GetAsync(AiEndpointSettings.SettingKey(AiProviderNames.LmStudio)));
        Assert.Equal("gemma-local-model", await settings.GetAsync(AiModelCatalog.SettingKey(AiProviderNames.LmStudio)));
        Assert.Empty(storage.Keys);
        Assert.Equal("Key optional", vm.ConnectionStatus);

        var reloaded = CreateViewModel(test, storage, new FakeAiConnectionService());
        await reloaded.LoadAsync();
        Assert.Equal("http://localhost:1234/v1", reloaded.BaseUrl);
        Assert.Equal("gemma-local-model", reloaded.LocalModelId);
    }

    [Fact]
    public async Task TestConnectionAsync_LmStudioCanConnectWithoutAKeyAndPassesItsEndpoint()
    {
        using var test = await TestDatabase.CreateAsync();
        var connection = new FakeAiConnectionService();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), connection);
        vm.SelectedAiProvider = AiProviderNames.LmStudio;
        vm.BaseUrl = "http://localhost:1234/v1";

        await vm.TestConnectionAsync();

        Assert.Equal(1, connection.CallCount);
        Assert.Equal((AiProviderNames.LmStudio, string.Empty), connection.LastRequest);
        Assert.Equal("http://localhost:1234/v1", connection.LastBaseUrl);
        Assert.Equal("Connected", vm.ConnectionStatus);
    }

    [Fact]
    public async Task SaveAsync_RejectsUnsafeCustomEndpointBeforeWritingProviderSettings()
    {
        using var test = await TestDatabase.CreateAsync();
        var settings = new UserSettingsRepository(test.Factory);
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        vm.SelectedAiProvider = AiProviderNames.LmStudio;
        vm.BaseUrl = "http://remote.example/v1";
        vm.LocalModelId = "gemma";

        await vm.SaveAsync();

        Assert.Contains("HTTPS", vm.StatusMessage);
        Assert.Null(await settings.GetAsync(AiProviderNames.SettingKey));
    }

    [Fact]
    public async Task SaveAsync_WhenCredentialStorageFails_ReportsErrorAndClearsBusy()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage { ThrowOnSave = true };
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        vm.ApiKey = AnthropicKey;

        await vm.SaveAsync();

        Assert.Contains("select Save Settings to try again", vm.StatusMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task LoadApiKeyForSelectedProvider_KeepsKeysSeparatePerProvider()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        storage.Keys["Anthropic"] = AnthropicKey;
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        await vm.LoadAsync();

        vm.SelectedAiProvider = "OpenAI";
        await vm.LoadApiKeyForSelectedProviderAsync();
        Assert.Equal(string.Empty, vm.ApiKey);
        Assert.Equal("Not configured", vm.ConnectionStatus);

        vm.SelectedAiProvider = "Anthropic";
        await vm.LoadApiKeyForSelectedProviderAsync();
        Assert.Equal(AnthropicKey, vm.ApiKey);
        Assert.Equal("Configured", vm.ConnectionStatus);
    }

    [Theory]
    [InlineData("", "Not configured", "Enter an API key before testing.")]
    [InlineData("short", "Invalid key", "The API key appears to be too short.")]
    public async Task TestConnectionAsync_BlankOrInvalidKey_DoesNotCallProvider(
        string key, string expectedStatus, string expectedMessage)
    {
        using var test = await TestDatabase.CreateAsync();
        var connection = new FakeAiConnectionService();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), connection);
        vm.ApiKey = key;

        await vm.TestConnectionAsync();

        Assert.Equal(0, connection.CallCount);
        Assert.Equal(expectedStatus, vm.ConnectionStatus);
        Assert.Equal(expectedMessage, vm.StatusMessage);
    }

    [Theory]
    [InlineData(true, "Connected")]
    [InlineData(false, "Error")]
    public async Task TestConnectionAsync_ShowsProviderResult_AndSendsTrimmedKey(bool success, string expectedStatus)
    {
        using var test = await TestDatabase.CreateAsync();
        var connection = new FakeAiConnectionService { Result = new AiConnectionResult(success, "provider said so") };
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), connection);
        vm.ApiKey = $" {AnthropicKey} ";

        await vm.TestConnectionAsync();

        Assert.Equal(1, connection.CallCount);
        Assert.Equal(("Anthropic", AnthropicKey), connection.LastRequest);
        Assert.Equal(expectedStatus, vm.ConnectionStatus);
        Assert.Contains("provider said so", vm.StatusMessage);
        if (!success)
            Assert.Contains("select Test Connection to try again", vm.StatusMessage);
        Assert.False(vm.IsBusy);
    }

    // ---------------------------------------------------------------- credential store failures

    [Fact]
    public async Task LoadApiKeyForSelectedProvider_WhenTheStoreFails_SaysSoInsteadOfNotConfigured()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage { ThrowOnGet = true };
        var logger = new CapturingLogger<SettingsViewModel>();
        var vm = new SettingsViewModel(new UserSettingsRepository(test.Factory), storage, new FakeAiConnectionService(), logger);

        await vm.LoadApiKeyForSelectedProviderAsync();

        Assert.Equal("Unavailable", vm.ConnectionStatus);
        Assert.Contains("couldn't be read", vm.StatusMessage);
        Assert.Equal(string.Empty, vm.ApiKey);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task LoadAsync_WhenTheStoreFails_KeepsTheExplanationOnThePage()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage { ThrowOnGet = true }, new FakeAiConnectionService());

        await vm.LoadAsync();

        Assert.Equal("Unavailable", vm.ConnectionStatus);
        Assert.Contains("couldn't be read", vm.StatusMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task TestConnectionAsync_Success_IsStillReported_WhenTheSavedKeyCannotBeRead()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        vm.ApiKey = AnthropicKey;
        storage.ThrowOnGet = true;
        ConnectionTestFeedback? feedback = null;
        vm.ConnectionTested += (_, f) => feedback = f;

        await vm.TestConnectionAsync();

        Assert.Equal("Connected", vm.ConnectionStatus);
        Assert.NotNull(feedback);
        Assert.True(feedback!.Success);
        Assert.Contains("Save Settings", feedback.Message);
    }

    [Fact]
    public async Task TestConnectionAsync_WhenServiceThrows_ReportsError()
    {
        using var test = await TestDatabase.CreateAsync();
        var connection = new FakeAiConnectionService { Throw = true };
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), connection);
        vm.ApiKey = AnthropicKey;

        await vm.TestConnectionAsync();

        Assert.Equal("Error", vm.ConnectionStatus);
        Assert.Contains("select Test Connection to try again", vm.StatusMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task TestConnectionAsync_SuccessWithUnsavedKey_TellsUserToSave()
    {
        using var test = await TestDatabase.CreateAsync();
        var connection = new FakeAiConnectionService { Result = new AiConnectionResult(true, "Anthropic connection successful.") };
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), connection);
        var raised = CaptureFeedback(vm);
        vm.ApiKey = AnthropicKey;

        await vm.TestConnectionAsync();

        var (feedback, wasBusy) = Assert.Single(raised);
        Assert.False(wasBusy);
        Assert.True(feedback.Success);
        Assert.Equal("Connection successful", feedback.Title);
        Assert.StartsWith("Anthropic connection successful.", feedback.Message);
        Assert.Contains("Click Save Settings to keep it.", feedback.Message);
    }

    [Fact]
    public async Task TestConnectionAsync_SuccessWithSavedKey_DoesNotAskToSave()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage();
        storage.Keys["Anthropic"] = AnthropicKey;
        var connection = new FakeAiConnectionService { Result = new AiConnectionResult(true, "Anthropic connection successful.") };
        var vm = CreateViewModel(test, storage, connection);
        var raised = CaptureFeedback(vm);
        await vm.LoadAsync();

        vm.ApiKey = $" {AnthropicKey} ";
        await vm.TestConnectionAsync();

        var (feedback, _) = Assert.Single(raised);
        Assert.True(feedback.Success);
        Assert.Equal("Anthropic connection successful.", feedback.Message);
    }

    [Fact]
    public async Task TestConnectionAsync_ProviderRejectsKey_ShowsFailure()
    {
        using var test = await TestDatabase.CreateAsync();
        var connection = new FakeAiConnectionService { Result = new AiConnectionResult(false, "Anthropic rejected the API key.") };
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), connection);
        var raised = CaptureFeedback(vm);
        vm.ApiKey = AnthropicKey;

        await vm.TestConnectionAsync();

        var (feedback, _) = Assert.Single(raised);
        Assert.Equal("Connection failed", feedback.Title);
        Assert.False(feedback.Success);
        Assert.Contains("Anthropic rejected the API key.", feedback.Message);
        Assert.Contains("select Test Connection to try again", feedback.Message);
    }

    [Fact]
    public async Task LoadAsync_WhenSettingsCannotBeRead_LogsAndShowsAFriendlyMessage()
    {
        var failure = new InvalidOperationException("SQLite Error 1: no such table: UserSettings");
        var logger = new CapturingLogger<SettingsViewModel>();
        var vm = new SettingsViewModel(
            new ThrowingSettingsRepository(failure), new FakeApiKeyStorage(), new FakeAiConnectionService(), logger);

        await vm.LoadAsync();

        Assert.False(vm.IsBusy);
        Assert.DoesNotContain("SQLite", vm.StatusMessage);
        Assert.Contains("couldn't be loaded", vm.StatusMessage);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(failure, entry.Exception);
    }

    [Fact]
    public async Task TestConnectionAsync_ServiceThrows_ShowsFailure()
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService { Throw = true });
        var raised = CaptureFeedback(vm);
        vm.ApiKey = AnthropicKey;

        await vm.TestConnectionAsync();

        var (feedback, _) = Assert.Single(raised);
        Assert.False(feedback.Success);
        Assert.Equal("Connection failed", feedback.Title);
        Assert.Contains("select Test Connection to try again", feedback.Message);
    }

    [Theory]
    [InlineData("", "Enter an API key before testing.")]
    [InlineData("short", "The API key appears to be too short.")]
    public async Task TestConnectionAsync_BlankOrInvalidKey_ShowsNotTested(string key, string expectedMessage)
    {
        using var test = await TestDatabase.CreateAsync();
        var vm = CreateViewModel(test, new FakeApiKeyStorage(), new FakeAiConnectionService());
        var raised = CaptureFeedback(vm);
        vm.ApiKey = key;

        await vm.TestConnectionAsync();

        var (feedback, _) = Assert.Single(raised);
        Assert.Equal(new ConnectionTestFeedback(false, "Connection not tested", expectedMessage), feedback);
    }

    private static AiModelOption ModelOf(string provider, string id) =>
        AiModelCatalog.ForProvider(provider).Single(model => model.Id == id);

    /// <summary>Records each ConnectionTested event and whether IsBusy was still set when it fired.</summary>
    private static List<(ConnectionTestFeedback Feedback, bool WasBusy)> CaptureFeedback(SettingsViewModel vm)
    {
        var raised = new List<(ConnectionTestFeedback, bool)>();
        vm.ConnectionTested += (_, feedback) => raised.Add((feedback, vm.IsBusy));
        return raised;
    }

    private static SettingsViewModel CreateViewModel(
        TestDatabase test, FakeApiKeyStorage storage, FakeAiConnectionService connection)
        => new(new UserSettingsRepository(test.Factory), storage, connection, NullLogger<SettingsViewModel>.Instance);

    private sealed class ThrowingSettingsRepository(Exception failure) : IUserSettingsRepository
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => Task.FromException<string?>(failure);

        public Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromException<IReadOnlyDictionary<string, string>>(failure);

        public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
            => Task.FromException(failure);

        public Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
            => Task.FromException<bool>(failure);
    }

    /// <summary>In-memory stand-in for the app-side Windows encrypted key store.</summary>
    private sealed class FakeApiKeyStorage : IApiKeyStorageService
    {
        public Dictionary<string, string> Keys { get; } = [];
        public bool ThrowOnSave { get; init; }
        public bool ThrowOnGet { get; set; }

        public Task<string?> GetApiKeyAsync(string provider, CancellationToken cancellationToken = default)
            => ThrowOnGet
                ? Task.FromException<string?>(new InvalidOperationException("vault unavailable"))
                : Task.FromResult(Keys.GetValueOrDefault(provider));

        public Task SaveApiKeyAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
        {
            if (ThrowOnSave)
                throw new InvalidOperationException("vault unavailable");
            Keys[provider] = apiKey;
            return Task.CompletedTask;
        }

        public Task DeleteApiKeyAsync(string provider, CancellationToken cancellationToken = default)
            => Task.FromResult(Keys.Remove(provider));
    }

    /// <summary>Records calls instead of reaching a live AI provider.</summary>
    private sealed class FakeAiConnectionService : IAiConnectionService
    {
        public AiConnectionResult Result { get; init; } = new(true, "ok");
        public bool Throw { get; init; }
        public int CallCount { get; private set; }
        public (string Provider, string ApiKey)? LastRequest { get; private set; }
        public string? LastBaseUrl { get; private set; }

        public Task<AiConnectionResult> TestConnectionAsync(string provider, string apiKey, string? baseUrl = null)
        {
            CallCount++;
            LastRequest = (provider, apiKey);
            LastBaseUrl = baseUrl;
            return Throw
                ? Task.FromException<AiConnectionResult>(new HttpRequestException("network down"))
                : Task.FromResult(Result);
        }
    }
}
