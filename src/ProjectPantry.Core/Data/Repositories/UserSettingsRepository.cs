using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;

namespace ProjectPantry.Core.Data.Repositories;

/// <inheritdoc cref="IUserSettingsRepository"/>
public sealed class UserSettingsRepository(IDbContextFactory<PantryDbContext> contextFactory) : IUserSettingsRepository
{
    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.UserSettings.AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.UserSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken);
    }

    public async Task SetAsync(string key, string value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var existing = await db.UserSettings.FindAsync([key], cancellationToken);
        if (existing is null)
            db.UserSettings.Add(new UserSettingEntity { Key = key, Value = value });
        else
            existing.Value = value;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var deleted = await db.UserSettings.Where(s => s.Key == key).ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }
}
