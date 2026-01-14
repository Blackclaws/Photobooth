namespace Photobooth.Web.Infrastructure.LiveView;

/// <summary>
/// Service for streaming live view from the camera.
/// Runs as a hosted service - automatically starts with the app.
/// </summary>
public interface ILiveViewService
{
    /// <summary>
    /// Whether live view is currently streaming frames.
    /// </summary>
    bool IsStreaming { get; }

    /// <summary>
    /// Whether live view is paused (e.g., during capture).
    /// </summary>
    bool IsPaused { get; }

    /// <summary>
    /// Pauses live view temporarily (e.g., for capture).
    /// </summary>
    Task PauseAsync(CancellationToken ct = default);

    /// <summary>
    /// Resumes live view after pause.
    /// </summary>
    Task ResumeAsync(CancellationToken ct = default);

    /// <summary>
    /// Gets an async enumerable of JPEG frame bytes.
    /// </summary>
    IAsyncEnumerable<byte[]> GetFramesAsync(CancellationToken ct = default);
}
