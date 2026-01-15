namespace Photobooth.Web.Infrastructure.Input;

/// <summary>
/// Service for monitoring footpedal input device.
/// </summary>
public interface IFootpedalService
{
    /// <summary>
    /// Raised when the footpedal triggers a capture.
    /// </summary>
    event EventHandler? CaptureTriggered;

    /// <summary>
    /// Whether the footpedal device is connected and being monitored.
    /// </summary>
    bool IsConnected { get; }
}
