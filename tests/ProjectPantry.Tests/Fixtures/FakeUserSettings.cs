using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Fixtures;

/// <summary>Settings in a dictionary, for tests that don't need the database.</summary>
internal sealed class FakeUserSettings : IUserSettingsRepository
{
    public Dictionary<string, string> Values { get; } = [];
    public Exception? Throw { get; set; }

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Throw is not null) throw Throw;
        return Task.FromResult(Values.GetValueOrDefault(key));
    }

    public Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyDictionary<string, string>>(Values);

    public Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        Values[key] = value;
        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
        => Task.FromResult(Values.Remove(key));
}

/// <summary>API keys in a dictionary. The real one uses Windows Credential Locker, which Core can't reach.</summary>
internal sealed class FakeApiKeys : IApiKeyStorageService
{
    public Dictionary<string, string> Keys { get; } = [];
    public Exception? Throw { get; set; }

    public string? GetApiKey(string provider)
    {
        if (Throw is not null) throw Throw;
        return Keys.GetValueOrDefault(provider);
    }

    public void SaveApiKey(string provider, string apiKey) => Keys[provider] = apiKey;

    public void DeleteApiKey(string provider) => Keys.Remove(provider);
}
