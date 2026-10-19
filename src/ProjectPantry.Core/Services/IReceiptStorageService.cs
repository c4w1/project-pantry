// Core/Services/IReceiptStorageService.cs
namespace ProjectPantry.Core.Services;

/// <summary>A receipt image saved in local application storage, keyed by its ReceiptId.</summary>
/// <param name="ReceiptId">The pipeline-wide ID assigned at upload.</param>
/// <param name="ContentType">image/jpeg, image/png or image/webp.</param>
/// <param name="Path">Location of the stored copy. Never log it or show it to the user.</param>
public sealed record StoredReceipt(Guid ReceiptId, string ContentType, string Path);

/// <summary>
/// REC-05. Keeps a private copy of every uploaded receipt so it can be reviewed or reprocessed later,
/// even if the user moves or deletes the original. Files are named by ReceiptId only, never by the
/// user's file name.
/// </summary>
public interface IReceiptStorageService
{
    /// <summary>
    /// Copies <paramref name="sourcePath"/> into storage as the receipt <paramref name="receiptId"/>.
    /// Saving the same ID again replaces the stored copy. Never leaves a partial file behind.
    /// </summary>
    /// <exception cref="IOException">The source could not be read or the copy could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the source or storage folder was denied.</exception>
    Task<StoredReceipt> SaveAsync(Guid receiptId, string sourcePath, string contentType, CancellationToken cancellationToken = default);

    /// <summary>Returns the stored receipt, or null if none exists for this ID.</summary>
    StoredReceipt? Find(Guid receiptId);

    /// <summary>Opens the stored image for reading. The caller owns and disposes the stream.</summary>
    Stream OpenRead(StoredReceipt receipt);

    /// <summary>Deletes the stored copy. Does nothing if it doesn't exist.</summary>
    void Delete(Guid receiptId);
}