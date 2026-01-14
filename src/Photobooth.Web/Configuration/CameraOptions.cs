namespace Photobooth.Web.Configuration;

/// <summary>
/// Configuration options for camera control.
/// </summary>
public sealed class CameraOptions
{
    public const string SectionName = "Camera";

    /// <summary>
    /// Command to execute for capturing an image.
    /// </summary>
    public string CaptureCommand { get; set; } = "gphoto2 --capture-image-and-download";

    /// <summary>
    /// Expected success message in command output.
    /// </summary>
    public string SuccessMessage { get; set; } = "New file is in location";

    /// <summary>
    /// Filename pattern for downloaded JPG from camera.
    /// </summary>
    public string JpgFilename { get; set; } = "capt0000.jpg";

    /// <summary>
    /// Filename pattern for downloaded RAW from camera.
    /// </summary>
    public string RawFilename { get; set; } = "capt0000.nef";

    /// <summary>
    /// Command to start live view streaming.
    /// </summary>
    public string LiveViewCommand { get; set; } = "gphoto2 --capture-movie --stdout";

    /// <summary>
    /// Delay in milliseconds after stopping live view before capture.
    /// </summary>
    public int LiveViewStopDelayMs { get; set; } = 500;

    /// <summary>
    /// Timeout in seconds for capture operation.
    /// </summary>
    public int CaptureTimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// Number of capture retry attempts on failure.
    /// </summary>
    public int CaptureRetryCount { get; set; } = 2;

    /// <summary>
    /// Delay in milliseconds between capture retries.
    /// </summary>
    public int CaptureRetryDelayMs { get; set; } = 500;
}
