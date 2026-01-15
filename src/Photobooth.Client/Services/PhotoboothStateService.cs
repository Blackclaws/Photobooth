using Photobooth.Shared;

namespace Photobooth.Client.Services;

/// <summary>
/// Client-side state management for the photobooth UI.
/// </summary>
public sealed class PhotoboothStateService
{
    private readonly PhotoboothApiClient _api;

    public PhotoboothState CurrentState { get; private set; } = PhotoboothState.Start;
    public string? LastCapturedImage { get; private set; }
    public string? LastCapturedImageUrl { get; private set; }
    public string? ErrorMessage { get; private set; }
    public ClientConfig? Config { get; private set; }

    public event Action? StateChanged;

    public PhotoboothStateService(PhotoboothApiClient api)
    {
        _api = api;
    }

    public async Task InitializeAsync()
    {
        // Retry config load until successful
        while (Config is null)
        {
            Config = await _api.GetConfigAsync();

            if (Config is null)
            {
                await Task.Delay(2000);
            }
        }

        NotifyStateChanged();
    }

    public void StartCountdown()
    {
        ErrorMessage = null;
        TransitionTo(PhotoboothState.Countdown);
    }

    public async Task CaptureAsync()
    {
        TransitionTo(PhotoboothState.Capturing);

        var result = await _api.CaptureAsync();

        if (result.Success)
        {
            LastCapturedImage = result.FileName;
            LastCapturedImageUrl = result.ImageUrl;
            TransitionTo(PhotoboothState.Result);
        }
        else
        {
            ErrorMessage = result.ErrorMessage ?? "Capture failed";
            TransitionTo(PhotoboothState.Error);
        }
    }

    /// <summary>
    /// Performs immediate capture without countdown.
    /// Used by footpedal and other instant-capture triggers.
    /// </summary>
    public async Task InstantCaptureAsync()
    {
        // Ignore if already capturing
        if (CurrentState == PhotoboothState.Capturing)
            return;

        // Reset to start state first if not there
        if (CurrentState != PhotoboothState.Start)
        {
            LastCapturedImage = null;
            LastCapturedImageUrl = null;
            ErrorMessage = null;
        }

        // Go directly to capturing (skip countdown)
        await CaptureAsync();
    }

    public void Reset()
    {
        LastCapturedImage = null;
        LastCapturedImageUrl = null;
        ErrorMessage = null;
        TransitionTo(PhotoboothState.Start);
    }

    private void TransitionTo(PhotoboothState newState)
    {
        CurrentState = newState;
        NotifyStateChanged();
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();
}
