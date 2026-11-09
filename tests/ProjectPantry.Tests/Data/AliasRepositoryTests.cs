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
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);

        Assert.Empty(await repository.LookupAsync(["BNLS CHKN BRST"], "Kroger"));
        Assert.Empty(await repository.LookupAsync([], null));
    }

    [Fact]
    public async Task UpsertAsync_InsertsWithCreatedAndConfirmedTimestamps()
    {
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory, new TestTimeProvider(Monday));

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
        using var db = await TestDatabase.CreateAsync();
        var clock = new TestTimeProvider(Monday);
        var repository = new AliasRepository(db.Factory, clock);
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
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);

        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], null);
        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Limes")], "  ");

        var alias = Assert.Single(await AllAsync(db));
        Assert.Null(alias.Store);
        Assert.Equal("Limes", alias.IngredientName);
    }

    [Fact]
    public async Task UpsertAsync_LastItemWinsForARepeatedKey()
    {
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);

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
        using var db = await TestDatabase.CreateAsync();
        var clock = new TestTimeProvider(Monday);
        var repository = new AliasRepository(db.Factory, clock);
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
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);

        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpsertAsync([new ConfirmedReceiptItem(key, name)], null));
        Assert.Empty(await AllAsync(db));
    }

    [Fact]
    public async Task UpsertAsync_RejectsAnIngredientNameLongerThanTheIngredientsTableAllows()
    {
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.UpsertAsync([new ConfirmedReceiptItem("MILK", new string('M', 101))], null));
    }

    [Fact]
    public async Task Schema_RejectsDuplicateStorelessKeys()
    {
        using var db = await TestDatabase.CreateAsync();
        await using var context = db.Factory.CreateDbContext();
        context.IngredientAliases.AddRange(
            new IngredientAliasEntity { NormalizedKey = "LIMES", IngredientName = "Lime" },
            new IngredientAliasEntity { NormalizedKey = "LIMES", IngredientName = "Limes" });

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task Schema_AllowsTheSameKeyAtDifferentStores()
    {
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);

        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], "Aldi");
        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], "Kroger");
        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], null);

        Assert.Equal(3, (await AllAsync(db)).Count);
    }

    [Fact]
    public async Task UpsertAsync_CutsAnOverLongStoreNameTheSameWayForLookup()
    {
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);
        var store = new string('S', 150);

        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], store);

        Assert.Equal(100, Assert.Single(await AllAsync(db)).Store!.Length);
        Assert.Equal("Lime", (await repository.LookupAsync(["LIMES"], store))["LIMES"].IngredientName);
    }

    [Fact]
    public async Task StageUpsertAsync_WritesNothingUntilTheCallerSaves()
    {
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);
        await using var context = db.Factory.CreateDbContext();

        await repository.StageUpsertAsync(context, [new ConfirmedReceiptItem("LIMES", "Lime")], "Aldi");
        Assert.Empty(await AllAsync(db));

        await context.SaveChangesAsync();
        Assert.Equal("Lime", Assert.Single(await AllAsync(db)).IngredientName);
    }

    [Fact]
    public async Task StageUpsertAsync_RollsBackWithTheCallersTransaction()
    {
        using var db = await TestDatabase.CreateAsync();
        var repository = new AliasRepository(db.Factory);
        await repository.UpsertAsync([new ConfirmedReceiptItem("LIMES", "Lime")], "Aldi");

        await using (var context = db.Factory.CreateDbContext())
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            await repository.StageUpsertAsync(context,
            [
                new ConfirmedReceiptItem("LIMES", "Key Lime"),
                new ConfirmedReceiptItem("BANANAS", "Banana")
            ], "Aldi");
            await context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        Assert.Equal("Lime", Assert.Single(await AllAsync(db)).IngredientName);
    }

    private static async Task<List<IngredientAliasEntity>> AllAsync(TestDatabase db)
    {
        await using var context = db.Factory.CreateDbContext();
        return await context.IngredientAliases.AsNoTracking().ToListAsync();
    }

    /// <summary>A clock tests can set and advance.</summary>
    private sealed class TestTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
