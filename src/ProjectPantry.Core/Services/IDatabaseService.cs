namespace ProjectPantry.Core.Services;

/// <summary>Owns the database lifecycle (DB-02, DB-06).</summary>
public interface IDatabaseService
{
    /// <summary>True once <see cref="InitializeAsync"/> has completed.</summary>
    bool IsInitialized { get; }

    /// <summary>
    /// Creates the database file if needed and applies any pending migrations.
    /// Safe to call more than once. Call at app startup before any repository is used.
    /// </summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
