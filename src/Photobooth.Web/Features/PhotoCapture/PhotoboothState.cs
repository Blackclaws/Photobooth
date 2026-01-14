namespace Photobooth.Web.Features.PhotoCapture;

/// <summary>
/// Represents the current state of the photobooth workflow.
/// </summary>
public enum PhotoboothState
{
    /// <summary>
    /// Initial state showing "Take Photo" button.
    /// </summary>
    Start,

    /// <summary>
    /// Countdown in progress (with optional live view).
    /// </summary>
    Countdown,

    /// <summary>
    /// Camera is capturing/processing the image.
    /// </summary>
    Capturing,

    /// <summary>
    /// Displaying the captured result with action buttons.
    /// </summary>
    Result,

    /// <summary>
    /// An error occurred during capture.
    /// </summary>
    Error
}
