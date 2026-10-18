// Core/Services/ReceiptStorageService.cs
namespace ProjectPantry.Core.Services;

/// <summary>
/// Stores receipt images under %LOCALAPPDATA%\ProjectPantry\receipts as {receiptId:N}.{ext}.
/// The constructor does no I/O (ValidateOnBuild constructs the graph at startup); the folder is
/// created on the first save.
/// </summary>
public sealed class ReceiptStorageService : IReceiptStorageService
{
    private const int BufferSize = 81920;

    private static readonly Dictionary<string, string> ExtensionByContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
    };

    private static readonly Dictionary<string, string> ContentTypeByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
    };

    private readonly string _root;

    /// <param name="rootDirectory">Override for tests. Null uses the app's local data folder.</param>
    public ReceiptStorageService(string? rootDirectory = null) =>
        _root = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProjectPantry", "receipts");

    public async Task<StoredReceipt> SaveAsync(
        Guid receiptId, string sourcePath, string contentType, CancellationToken cancellationToken = default)
    {
        if (receiptId == Guid.Empty)
            throw new ArgumentException("ReceiptId must not be empty.", nameof(receiptId));
        if (!ExtensionByContentType.TryGetValue(contentType, out var extension))
            throw new ArgumentException($"Unsupported content type '{contentType}'.", nameof(contentType));
        cancellationToken.ThrowIfCancellationRequested();

        Directory.CreateDirectory(_root);

        var finalPath = Path.Combine(_root, receiptId.ToString("N") + extension);
        var tempPath = Path.Combine(_root, receiptId.ToString("N") + ".tmp");

        try
        {
            // Copy to a temp name first so a crash or cancellation can't leave a half-written image
            // that looks like a real receipt.
            await using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                             BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var destination = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             BufferSize, FileOptions.Asynchronous))
            {
                await source.CopyToAsync(destination, BufferSize, cancellationToken);
            }

            File.Move(tempPath, finalPath, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }

        return new StoredReceipt(receiptId, contentType, finalPath);
    }

    public StoredReceipt? Find(Guid receiptId)
    {
        if (receiptId == Guid.Empty || !Directory.Exists(_root))
            return null;

        foreach (var file in Directory.EnumerateFiles(_root, receiptId.ToString("N") + ".*"))
        {
            // Skips the .tmp file from an interrupted save.
            if (ContentTypeByExtension.TryGetValue(Path.GetExtension(file), out var contentType))
                return new StoredReceipt(receiptId, contentType, file);
        }
        return null;
    }

    public Stream OpenRead(StoredReceipt receipt) =>
        new FileStream(receipt.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
            BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

    public void Delete(Guid receiptId)
    {
        var stored = Find(receiptId);
        if (stored is not null)
            File.Delete(stored.Path);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}