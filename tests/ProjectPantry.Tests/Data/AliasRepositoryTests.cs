using Microsoft.EntityFrameworkCore;
using ProjectPantry.Core.Data.Entities;
using ProjectPantry.Core.Data.Repositories;
using ProjectPantry.Core.Models.Receipts;

namespace ProjectPantry.Tests.Data;

public sealed class AliasRepositoryTests
{
    private static readonly DateTimeOffset Monday = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task LookupAsync_ReturnsNothingForUnknownKeys()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var repository = new AliasRepository(db);

        Assert.Empty(await repository.LookupAsync(["BNLS CHKN BRST"], "Kroger"));
        Assert.Empty(await repository.LookupAsync([], null));
    }

    [Fact]
    public async Task UpsertAsync_InsertsWithCreatedAndConfirmedTimestamps()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var repository = new AliasRepository(db, new TestTimeProvider(Monday));

        await repository.UpsertAsync([new ConfirmedReceiptItem("BNLS CHKN BRST", " Chicken Breast ")], " Kroger ");

        var alias = (await repository.LookupAsync(["BNLS CHKN BRST", "OTHER"], "Kroger"))["BNLS CHKN BRST"];
        Assert.Equal("Chicken Breast", alias.IngredientName);
        Assert.Equal("Kroger", alias.Store);
        Assert.Equal(Monday.UtcDateTime, alias.CreatedAt);
        Assert.Equal(Monday.UtcDateTime, alias.ConfirmedAt);
    }

    [Fact]
    public async Task UpsertAsync_UpdatesTheNameAndConfirmedAtButKeepsCreatedAt()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var clock = new TestTimeProvider(Monday);
        var repository = new AliasRepository(db, clock);
        await repository.UpsertAsync([new ConfirmedReceiptItem("GRND BF 80/20", "Beef")], "Kroger");

        clock.Now = Monday.AddDays(3);
        await repository.UpsertAsync([new ConfirmedReceiptItem("GRND BF 80/20", "Ground Beef")], "KROGER");

        var alias = Assert.Single(await AllAsync(db));
        Assert.Equal("Ground Beef", alias.IngredientName);
        Assert.Equal(Monday.UtcDateTime, alias.CreatedAt);
        Assert.Equal(Monday.AddDays(3).UtcDateTime, alias.ConfirmedAt);
    }

    [Fact]
    public async Task UpsertAsync_KeepsOneStorelessRowPerKey()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var repository = new AliasRepository(db);

        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], null);
        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Limes")], "  ");

        var alias = Assert.Single(await AllAsync(db));
        Assert.Null(alias.Store);
        Assert.Equal("Limes", alias.IngredientName);
    }

    [Fact]
    public async Task UpsertAsync_LastItemWinsForARepeatedKey()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var repository = new AliasRepository(db);

        await repository.UpsertAsync(
        [
            new ConfirmedReceiptItem("GV SHRD MOZZ", "Cheese"),
            new ConfirmedReceiptItem("GV SHRD MOZZ", "Mozzarella Cheese")
        ], "Walmart");

        Assert.Equal("Mozzarella Cheese", Assert.Single(await AllAsync(db)).IngredientName);
    }

    [Fact]
    public async Task LookupAsync_PrefersTheStoreThenTheMostRecentConfirmation()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var clock = new TestTimeProvider(Monday);
        var repository = new AliasRepository(db, clock);
        await repository.UpsertAsync([new ConfirmedReceiptItem("BNLS CHKN BRST", "Chicken Breast")], "Kroger");
        clock.Now = Monday.AddHours(1);
        await repository.UpsertAsync([new ConfirmedReceiptItem("BNLS CHKN BRST", "Boneless Chicken Breast")], "Aldi");

        Assert.Equal("Chicken Breast", (await repository.LookupAsync(["BNLS CHKN BRST"], "kroger"))["BNLS CHKN BRST"].IngredientName);
        Assert.Equal("Boneless Chicken Breast", (await repository.LookupAsync(["BNLS CHKN BRST"], "Walmart"))["BNLS CHKN BRST"].IngredientName);
        Assert.Equal("Boneless Chicken Breast", (await repository.LookupAsync(["BNLS CHKN BRST"], null))["BNLS CHKN BRST"].IngredientName);
    }

    [Theory]
    [InlineData("", "Milk")]
    [InlineData("MILK 2% GAL", " ")]
    public async Task UpsertAsync_RejectsBlankValues(string key, string name)
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var repository = new AliasRepository(db);

        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync([new ConfirmedReceiptItem(key, name)], null));
        Assert.Empty(await AllAsync(db));
    }

    [Fact]
    public async Task UpsertAsync_RejectsAnIngredientNameLongerThanTheIngredientsTableAllows()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var repository = new AliasRepository(db);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.UpsertAsync([new ConfirmedReceiptItem("MILK", new string('M', 101))], null));
    }

    [Fact]
    public async Task Schema_RejectsDuplicateStorelessKeys()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        await using var context = db.CreateDbContext();
        context.IngredientAliases.AddRange(
            new IngredientAliasEntity { NormalizedKey = "LIMES", IngredientName = "Lime" },
            new IngredientAliasEntity { NormalizedKey = "LIMES", IngredientName = "Limes" });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Schema_AllowsTheSameKeyAtDifferentStores()
    {
        using var db = await InMemoryTestDatabase.CreateAsync();
        var repository = new AliasRepository(db);

        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], "Aldi");
        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], "Kroger");
        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], null);

        Assert.Equal(3, (await AllAsync(db)).Count);
    }

    private static async Task<List<IngredientAliasEntity>> AllAsync(InMemoryTestDatabase db)
    {
        await using var context = db.CreateDbContext();
        return await context.IngredientAliases.AsNoTracking().ToListAsync();
    }
}
