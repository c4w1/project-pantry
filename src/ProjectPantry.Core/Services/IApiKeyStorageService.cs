namespace ProjectPantry.Core.Services;

/// <summary>
/// Keeps each AI provider's API key in secure operating-system-backed storage.
/// A storage failure is distinct from a missing key and must be reported to the user.
/// </summary>
public interface IApiKeyStorageService
{
    /// <summary>Returns the saved key, or null only when no key is saved for this provider.</summary>
    Task<string?> GetApiKeyAsync(
        string provider,
        CancellationToken cancellationToken = default);

    Task SaveApiKeyAsync(
        string provider,
        string apiKey,
        CancellationToken cancellationToken = default);

    /// <summary>Removes the saved key. Does nothing when no key is stored.</summary>
    Task DeleteApiKeyAsync(
        string provider,
        CancellationToken cancellationToken = default);
}
