namespace Photobooth.Web.Infrastructure.Camera;

/// <summary>
/// Service for controlling camera capture operations.
/// Live view is handled separately by ILiveViewService.
/// </summary>
public interface ICameraService
{
    /// <summary>
    /// Captures an image and returns the result.
    /// </summary>
    Task<CaptureResult> CaptureAsync(CancellationToken ct = default);

    /// <summary>
    /// Indicates if the camera supports live view streaming.
    /// </summary>
    bool SupportsLiveView { get; }
}

/// <summary>
/// Result of a camera capture operation.
/// </summary>
public sealed record CaptureResult
{
    /// <summary>
    /// Whether the capture was successful.
    /// </summary>
    public required bool Success { get; init; }

    /// <summary>
    /// Path to the captured JPEG file.
    /// </summary>
    public string? JpegPath { get; init; }

    /// <summary>
    /// Path to the captured RAW file, if any.
    /// </summary>
    public string? RawPath { get; init; }

    /// <summary>
    /// Error message if capture failed.
    /// </summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Creates a failure result.
    /// </summary>
    public static CaptureResult Failure(string error) =>
        new() { Success = false, ErrorMessage = error };

    /// <summary>
    /// Creates a success result.
    /// </summary>
    public static CaptureResult Ok(string jpegPath, string? rawPath = null) =>
        new() { Success = true, JpegPath = jpegPath, RawPath = rawPath };
}
