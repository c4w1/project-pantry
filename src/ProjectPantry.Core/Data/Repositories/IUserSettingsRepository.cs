namespace ProjectPantry.Core.Data.Repositories;

/// <summary>
/// Reads and writes the UserSettings key/value table. Not for secrets:
/// the AI API key is stored in a Windows user-encrypted file (API-02).
/// </summary>
public interface IUserSettingsRepository
{
    /// <summary>The value for <paramref name="key"/>, or null if it isn't set.</summary>
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <summary>Inserts or overwrites the value for <paramref name="key"/>.</summary>
    Task SetAsync(string key, string value, CancellationToken cancellationToken = default);

    /// <summary>Returns false if the key wasn't set.</summary>
    Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default);
}
