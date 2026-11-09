using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ProjectPantry.Core.Data;
using ProjectPantry.Core.Helpers;
using ProjectPantry.Core.Services;
using ProjectPantry.Tests.Fixtures;

namespace ProjectPantry.Tests.Services;

public sealed class DatabaseStartupTests
{
    [Fact]
    public async Task TryInitializeAsync_ReturnsTrue_WhenTheDatabaseOpens()
    {
        var database = new FakeDatabaseService();
        var startup = new DatabaseStartup(database, NullLogger<DatabaseStartup>.Instance);

        Assert.True(await startup.TryInitializeAsync());
        Assert.Equal(1, database.Attempts);
    }

    [Fact]
    public async Task TryInitializeAsync_LogsAndReturnsFalse_WhenTheDatabaseFails()
    {
        var failure = new InvalidOperationException("disk is full");
        var logger = new CapturingLogger<DatabaseStartup>();
        var startup = new DatabaseStartup(new FakeDatabaseService { FailuresBeforeSuccess = 1, Failure = failure }, logger);

        Assert.False(await startup.TryInitializeAsync());

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Critical, entry.Level);
        Assert.Same(failure, entry.Exception);
    }

    [Fact]
    public async Task RecoverAsync_KeepsAskingAndRetryingUntilTheDatabaseOpens()
    {
        var database = new FakeDatabaseService { FailuresBeforeSuccess = 1 };
        var startup = new DatabaseStartup(database, NullLogger<DatabaseStartup>.Instance);
        var timesAsked = 0;

        var recovered = await startup.RecoverAsync(() =>
        {
            timesAsked++;
            return Task.FromResult(DatabaseFailureChoice.Retry);
        });

        Assert.True(recovered);
        Assert.Equal(2, database.Attempts);
        Assert.Equal(2, timesAsked);
    }

    [Fact]
    public async Task RecoverAsync_StopsWithoutRetrying_WhenTheUserQuits()
    {
        var database = new FakeDatabaseService { FailuresBeforeSuccess = 1 };
        var startup = new DatabaseStartup(database, NullLogger<DatabaseStartup>.Instance);

        var recovered = await startup.RecoverAsync(() => Task.FromResult(DatabaseFailureChoice.Quit));

        Assert.False(recovered);
        Assert.Equal(0, database.Attempts);
    }

    [Fact]
    public async Task RecoverAsync_StopsAfterRetrying_WhenTheUserThenQuits()
    {
        var database = new FakeDatabaseService { FailuresBeforeSuccess = 5 };
        var startup = new DatabaseStartup(database, NullLogger<DatabaseStartup>.Instance);
        var answers = new Queue<DatabaseFailureChoice>([DatabaseFailureChoice.Retry, DatabaseFailureChoice.Quit]);

        var recovered = await startup.RecoverAsync(() => Task.FromResult(answers.Dequeue()));

        Assert.False(recovered);
        Assert.Equal(1, database.Attempts);
    }

    [Fact]
    public void FailureMessage_GivesTheLogFolder()
    {
        Assert.Contains(LoggingConfiguration.DefaultLogDirectory, DatabaseStartup.FailureMessage);
    }

    [Fact]
    public async Task A_damaged_database_file_fails_and_retry_works_once_it_is_fixed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pantry-test-{Guid.NewGuid():N}.db");
        await File.WriteAllTextAsync(path, "this is not a SQLite database file, and it is long enough to be read as one");
        var factory = new PantryDbContextFactory(path);
        var startup = new DatabaseStartup(new DatabaseService(factory), NullLogger<DatabaseStartup>.Instance);

        try
        {
            Assert.False(await startup.TryInitializeAsync());

            var recovered = await startup.RecoverAsync(() =>
            {
                ReleaseConnections(factory);
                File.Delete(path);
                return Task.FromResult(DatabaseFailureChoice.Retry);
            });

            Assert.True(recovered);
            await using var db = factory.CreateDbContext();
            Assert.Empty(await db.Ingredients.ToListAsync());
        }
        finally
        {
            ReleaseConnections(factory);
            File.Delete(path);
        }
    }

    private static void ReleaseConnections(PantryDbContextFactory factory)
    {
        using var context = factory.CreateDbContext();
        using var connection = new SqliteConnection(context.Database.GetConnectionString());
        SqliteConnection.ClearPool(connection);
    }

    private sealed class FakeDatabaseService : IDatabaseService
    {
        public int FailuresBeforeSuccess { get; set; }
        public Exception Failure { get; init; } = new InvalidOperationException("simulated failure");
        public int Attempts { get; private set; }
        public bool IsInitialized { get; private set; }

        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            Attempts++;
            if (FailuresBeforeSuccess-- > 0)
                return Task.FromException(Failure);

            IsInitialized = true;
            return Task.CompletedTask;
        }
    }
}
