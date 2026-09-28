using ProjectPantry.Core.Data.Repositories;

namespace ProjectPantry.Tests.Data;

public class UserSettingsRepositoryTests
{
    [Fact]
    public async Task GetAsync_MissingKey_ReturnsNull()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new UserSettingsRepository(test.Factory);

        Assert.Null(await repo.GetAsync("Theme"));
    }

    [Fact]
    public async Task SetAsync_InsertsThenOverwrites()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new UserSettingsRepository(test.Factory);

        await repo.SetAsync("Theme", "Light");
        await repo.SetAsync("Theme", "Dark");

        Assert.Equal("Dark", await repo.GetAsync("Theme"));
        Assert.Single(await repo.GetAllAsync());
    }

    [Fact]
    public async Task GetAllAsync_ReturnsEverySetting()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new UserSettingsRepository(test.Factory);
        await repo.SetAsync("Theme", "Dark");
        await repo.SetAsync("DefaultUnit", "Gram");

        var all = await repo.GetAllAsync();

        Assert.Equal("Dark", all["Theme"]);
        Assert.Equal("Gram", all["DefaultUnit"]);
    }

    [Fact]
    public async Task DeleteAsync_RemovesKey()
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new UserSettingsRepository(test.Factory);
        await repo.SetAsync("Theme", "Dark");

        Assert.True(await repo.DeleteAsync("Theme"));
        Assert.False(await repo.DeleteAsync("Theme"));
        Assert.Null(await repo.GetAsync("Theme"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task SetAsync_BlankKey_Throws(string key)
    {
        using var test = await TestDatabase.CreateAsync();
        var repo = new UserSettingsRepository(test.Factory);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => repo.SetAsync(key, "x"));
    }
}
