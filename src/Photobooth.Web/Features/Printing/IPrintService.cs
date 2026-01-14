namespace Photobooth.Web.Features.Printing;

/// <summary>
/// Service for printing images.
/// </summary>
public interface IPrintService
{
    /// <summary>
    /// Prints the specified image.
    /// </summary>
    /// <param name="imageFileName">Filename of the image to print.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if print was successful.</returns>
    Task<PrintResult> PrintAsync(string imageFileName, CancellationToken ct = default);
}

/// <summary>
/// Result of a print operation.
/// </summary>
public sealed record PrintResult
{
    public required bool Success { get; init; }
    public string? ErrorMessage { get; init; }

    public static PrintResult Ok() => new() { Success = true };
    public static PrintResult Failure(string error) => new() { Success = false, ErrorMessage = error };
}
