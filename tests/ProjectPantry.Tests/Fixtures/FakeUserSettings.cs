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

/// <summary>API keys in a dictionary. The real one uses Windows user-encrypted storage, which Core can't reach.</summary>
internal sealed class FakeApiKeys : IApiKeyStorageService
{
    public Dictionary<string, string> Keys { get; } = [];
    public Exception? Throw { get; set; }

    public Task<string?> GetApiKeyAsync(string provider, CancellationToken cancellationToken = default)
    {
        if (Throw is not null) throw Throw;
        return Task.FromResult(Keys.GetValueOrDefault(provider));
    }

    public Task SaveApiKeyAsync(string provider, string apiKey, CancellationToken cancellationToken = default)
    {
        Keys[provider] = apiKey;
        return Task.CompletedTask;
    }

    public Task DeleteApiKeyAsync(string provider, CancellationToken cancellationToken = default)
        => Task.FromResult(Keys.Remove(provider));
}
