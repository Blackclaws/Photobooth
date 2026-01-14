namespace Photobooth.Shared;

/// <summary>
/// Represents the current state of the photobooth UI.
/// </summary>
public enum PhotoboothState
{
    Start,
    Countdown,
    Capturing,
    Result,
    Error
}
