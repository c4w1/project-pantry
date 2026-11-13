using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Services;

namespace ProjectPantry.App.Services;

/// <summary>
/// Keeps AI keys outside SQLite in a small file encrypted with Windows DPAPI.
/// The encrypted file can only be decrypted by the current Windows user.
/// </summary>
public sealed class WindowsApiKeyStorageService : IApiKeyStorageService
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ProjectPantry.ApiKeys.v1");
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private static string StoragePath => Path.Combine(AppPaths.DataDirectory, "api-keys.dat");

    public Task<string?> GetApiKeyAsync(
        string provider,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ReadKeys().GetValueOrDefault(provider);
        }, cancellationToken);

    public async Task SaveApiKeyAsync(
        string provider,
        string apiKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(provider))
        {
            throw new ArgumentException("Provider cannot be empty.", nameof(provider));
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("API key cannot be empty.", nameof(apiKey));
        }

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var keys = ReadKeys();
                keys[provider] = apiKey;
                WriteKeys(keys);
            }, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task DeleteApiKeyAsync(
        string provider,
        CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var keys = ReadKeys();
                if (!keys.Remove(provider))
                {
                    return;
                }

                if (keys.Count == 0)
                {
                    if (File.Exists(StoragePath))
                    {
                        File.Delete(StoragePath);
                    }

                    return;
                }

                WriteKeys(keys);
            }, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static Dictionary<string, string> ReadKeys()
    {
        if (!File.Exists(StoragePath))
        {
            return [];
        }

        try
        {
            var encrypted = File.ReadAllBytes(StoragePath);
            var plainText = ProtectedData.Unprotect(
                encrypted,
                Entropy,
                DataProtectionScope.CurrentUser);

            return JsonSerializer.Deserialize<Dictionary<string, string>>(plainText) ?? [];
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException(
                "The saved API key could not be decrypted for this Windows user.",
                ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("The saved API key store is invalid.", ex);
        }
    }

    private static void WriteKeys(Dictionary<string, string> keys)
    {
        var plainText = JsonSerializer.SerializeToUtf8Bytes(keys);
        var encrypted = ProtectedData.Protect(
            plainText,
            Entropy,
            DataProtectionScope.CurrentUser);
        var temporaryPath = $"{StoragePath}.tmp";

        File.WriteAllBytes(temporaryPath, encrypted);
        File.Move(temporaryPath, StoragePath, overwrite: true);
    }
}
