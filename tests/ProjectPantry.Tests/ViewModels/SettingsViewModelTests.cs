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
/// table in a temp SQLite database; only the Windows-only pieces (Credential Locker and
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
        Assert.Equal(string.Empty, vm.ApiKey);
        Assert.Equal("Not configured", vm.ConnectionStatus);
        Assert.False(vm.IsBusy);
    }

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
    public async Task SaveAsync_WhenCredentialStorageFails_ReportsErrorAndClearsBusy()
    {
        using var test = await TestDatabase.CreateAsync();
        var storage = new FakeApiKeyStorage { ThrowOnSave = true };
        var vm = CreateViewModel(test, storage, new FakeAiConnectionService());
        vm.ApiKey = AnthropicKey;

        await vm.SaveAsync();

        Assert.StartsWith("Failed to save settings:", vm.StatusMessage);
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
        vm.LoadApiKeyForSelectedProvider();
        Assert.Equal(string.Empty, vm.ApiKey);
        Assert.Equal("Not configured", vm.ConnectionStatus);

        vm.SelectedAiProvider = "Anthropic";
        vm.LoadApiKeyForSelectedProvider();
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
        Assert.Equal("provider said so", vm.StatusMessage);
        Assert.False(vm.IsBusy);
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
        Assert.StartsWith("Connection test failed:", vm.StatusMessage);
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
        Assert.Equal(new ConnectionTestFeedback(false, "Connection failed", "Anthropic rejected the API key."), feedback);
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
        Assert.StartsWith("Connection test failed:", feedback.Message);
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

    /// <summary>In-memory stand-in for Windows Credential Locker (App-side WindowsApiKeyStorageService).</summary>
    private sealed class FakeApiKeyStorage : IApiKeyStorageService
    {
        public Dictionary<string, string> Keys { get; } = [];
        public bool ThrowOnSave { get; init; }

        public string? GetApiKey(string provider) => Keys.GetValueOrDefault(provider);

        public void SaveApiKey(string provider, string apiKey)
        {
            if (ThrowOnSave)
                throw new InvalidOperationException("vault unavailable");
            Keys[provider] = apiKey;
        }

        public void DeleteApiKey(string provider) => Keys.Remove(provider);
    }

    /// <summary>Records calls instead of reaching a live AI provider.</summary>
    private sealed class FakeAiConnectionService : IAiConnectionService
    {
        public AiConnectionResult Result { get; init; } = new(true, "ok");
        public bool Throw { get; init; }
        public int CallCount { get; private set; }
        public (string Provider, string ApiKey)? LastRequest { get; private set; }

        public Task<AiConnectionResult> TestConnectionAsync(string provider, string apiKey)
        {
            CallCount++;
            LastRequest = (provider, apiKey);
            return Throw
                ? Task.FromException<AiConnectionResult>(new HttpRequestException("network down"))
                : Task.FromResult(Result);
        }
    }
}
