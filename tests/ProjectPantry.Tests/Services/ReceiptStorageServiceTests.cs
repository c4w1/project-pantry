using ProjectPantry.Core.Services;

namespace ProjectPantry.Tests.Services;

/// <summary>REC-05 tests. Everything lives in a per-test temp folder, never in %LOCALAPPDATA%.</summary>
public sealed class ReceiptStorageServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly string _root;
    private readonly ReceiptStorageService _storage;

    public ReceiptStorageServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pantry-storage-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _root = Path.Combine(_dir, "receipts");
        _storage = new ReceiptStorageService(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { /* best-effort cleanup */ }
        catch (UnauthorizedAccessException) { }
    }

    private string CreateSource(string name, string content = "image bytes")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Constructor_does_no_IO()
    {
        Assert.False(Directory.Exists(_root));
    }

    [Theory]
    [InlineData("image/jpeg", ".jpg")]
    [InlineData("image/png", ".png")]
    [InlineData("image/webp", ".webp")]
    [InlineData("IMAGE/PNG", ".png")]
    public async Task SaveAsync_copies_the_file_under_the_receipt_ID(string contentType, string extension)
    {
        var receiptId = Guid.NewGuid();
        var source = CreateSource("my receipt photo.bin", "the image");

        var stored = await _storage.SaveAsync(receiptId, source, contentType);

        Assert.Equal(receiptId, stored.ReceiptId);
        Assert.Equal(contentType, stored.ContentType);
        Assert.Equal(Path.Combine(_root, receiptId.ToString("N") + extension), stored.Path);
        Assert.Equal("the image", File.ReadAllText(stored.Path));
        Assert.DoesNotContain("my receipt photo", stored.Path);   // never named after the user's file
    }

    [Fact]
    public async Task SaveAsync_creates_the_folder_on_first_use()
    {
        await _storage.SaveAsync(Guid.NewGuid(), CreateSource("a.jpg"), "image/jpeg");

        Assert.True(Directory.Exists(_root));
    }

    [Fact]
    public async Task SaveAsync_leaves_the_original_where_it_was()
    {
        var source = CreateSource("a.jpg", "original");

        await _storage.SaveAsync(Guid.NewGuid(), source, "image/jpeg");

        Assert.Equal("original", File.ReadAllText(source));
    }

    [Fact]
    public async Task SaveAsync_again_with_the_same_ID_replaces_the_copy()
    {
        var receiptId = Guid.NewGuid();
        await _storage.SaveAsync(receiptId, CreateSource("first.jpg", "first"), "image/jpeg");

        var stored = await _storage.SaveAsync(receiptId, CreateSource("second.jpg", "second"), "image/jpeg");

        Assert.Equal("second", File.ReadAllText(stored.Path));
        Assert.Single(Directory.GetFiles(_root));
    }

    [Fact]
    public async Task SaveAsync_leaves_no_temporary_file_behind()
    {
        await _storage.SaveAsync(Guid.NewGuid(), CreateSource("a.jpg"), "image/jpeg");

        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Fact]
    public async Task SaveAsync_with_a_missing_source_throws_and_stores_nothing()
    {
        var receiptId = Guid.NewGuid();

        await Assert.ThrowsAnyAsync<IOException>(
            () => _storage.SaveAsync(receiptId, Path.Combine(_dir, "not-there.jpg"), "image/jpeg"));

        Assert.Null(_storage.Find(receiptId));
        Assert.Empty(Directory.GetFiles(_root));
    }

    [Fact]
    public async Task SaveAsync_when_already_cancelled_throws_and_stores_nothing()
    {
        var receiptId = Guid.NewGuid();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _storage.SaveAsync(receiptId, CreateSource("a.jpg"), "image/jpeg", cancelled.Token));

        Assert.Null(_storage.Find(receiptId));
    }

    [Theory]
    [InlineData("image/gif")]
    [InlineData("image/heic")]   // HEIC is converted before it is stored
    [InlineData("text/plain")]
    [InlineData("")]
    public async Task SaveAsync_rejects_a_content_type_it_cannot_store(string contentType)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _storage.SaveAsync(Guid.NewGuid(), CreateSource("a.bin"), contentType));
    }

    [Fact]
    public async Task SaveAsync_rejects_an_empty_receipt_ID()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => _storage.SaveAsync(Guid.Empty, CreateSource("a.jpg"), "image/jpeg"));
    }

    [Fact]
    public async Task Find_returns_the_stored_receipt_with_its_content_type()
    {
        var receiptId = Guid.NewGuid();
        var saved = await _storage.SaveAsync(receiptId, CreateSource("a.png"), "image/png");

        var found = _storage.Find(receiptId);

        Assert.NotNull(found);
        Assert.Equal(saved.Path, found!.Path);
        Assert.Equal("image/png", found.ContentType);
    }

    [Fact]
    public async Task Find_returns_null_for_an_unknown_ID_an_empty_ID_or_before_anything_is_saved()
    {
        Assert.Null(_storage.Find(Guid.NewGuid()));   // the folder doesn't exist yet

        await _storage.SaveAsync(Guid.NewGuid(), CreateSource("a.jpg"), "image/jpeg");

        Assert.Null(_storage.Find(Guid.NewGuid()));
        Assert.Null(_storage.Find(Guid.Empty));
    }

    [Fact]
    public void Find_ignores_the_temporary_file_of_an_interrupted_save()
    {
        var receiptId = Guid.NewGuid();
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, receiptId.ToString("N") + ".tmp"), "half a file");

        Assert.Null(_storage.Find(receiptId));
    }

    [Fact]
    public async Task OpenRead_returns_the_stored_bytes()
    {
        var stored = await _storage.SaveAsync(Guid.NewGuid(), CreateSource("a.jpg", "stored bytes"), "image/jpeg");

        using var stream = _storage.OpenRead(stored);
        using var reader = new StreamReader(stream);

        Assert.Equal("stored bytes", await reader.ReadToEndAsync());
    }

    [Fact]
    public async Task Delete_removes_the_stored_copy_and_only_that_one()
    {
        var removed = Guid.NewGuid();
        var kept = Guid.NewGuid();
        await _storage.SaveAsync(removed, CreateSource("a.jpg"), "image/jpeg");
        await _storage.SaveAsync(kept, CreateSource("b.jpg"), "image/jpeg");

        _storage.Delete(removed);

        Assert.Null(_storage.Find(removed));
        Assert.NotNull(_storage.Find(kept));
    }

    [Fact]
    public void Delete_does_nothing_when_there_is_no_stored_copy()
    {
        _storage.Delete(Guid.NewGuid());
        _storage.Delete(Guid.Empty);

        Assert.False(Directory.Exists(_root));
    }
}
