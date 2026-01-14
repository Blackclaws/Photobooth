namespace Photobooth.Web.Infrastructure.Storage;

/// <summary>
/// Repository for persisting the list of captured images.
/// </summary>
public interface IImageRepository
{
    /// <summary>
    /// Gets all stored image filenames.
    /// </summary>
    Task<IReadOnlyList<string>> GetAllFileNamesAsync(CancellationToken ct = default);

    /// <summary>
    /// Adds a new image filename to storage.
    /// </summary>
    Task AddAsync(string fileName, CancellationToken ct = default);

    /// <summary>
    /// Removes an image filename from storage.
    /// </summary>
    Task RemoveAsync(string fileName, CancellationToken ct = default);

    /// <summary>
    /// Clears all stored image filenames.
    /// </summary>
    Task ClearAsync(CancellationToken ct = default);
}
