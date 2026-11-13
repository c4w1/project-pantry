namespace ProjectPantry.Core.Services;

public interface IApiKeyStorageService
{
    /// <summary>
    /// Gets the key without blocking the UI thread. Implementations must keep
    /// the key out of application settings and logs.
    /// </summary>
    Task<string?> GetApiKeyAsync(
        string provider,
        CancellationToken cancellationToken = default);

    /// <summary>Saves a key to the platform's secure credential store.</summary>
    Task SaveApiKeyAsync(
        string provider,
        string apiKey,
        CancellationToken cancellationToken = default);

    /// <summary>Removes a key from the platform's secure credential store.</summary>
    Task DeleteApiKeyAsync(
        string provider,
        CancellationToken cancellationToken = default);
}
