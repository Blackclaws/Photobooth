using Photobooth.Shared;

namespace Photobooth.Client.Services;

/// <summary>
/// Client-side state management for the photobooth UI.
/// </summary>
public sealed class PhotoboothStateService
{
    private readonly PhotoboothApiClient _api;
    private readonly ILocalizationService _localization;

    public PhotoboothState CurrentState { get; private set; } = PhotoboothState.Start;
    public string? LastCapturedImage { get; private set; }
    public string? LastCapturedImageUrl { get; private set; }
    public string? ErrorMessage { get; private set; }
    public ClientConfig? Config { get; private set; }

    public event Action? StateChanged;

    public PhotoboothStateService(PhotoboothApiClient api, ILocalizationService localization)
    {
        _api = api;
        _localization = localization;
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

        // Initialize localization with server-configured language
        await _localization.InitializeAsync(Config.Language);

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
    /// Called when server starts a capture (e.g., footpedal pressed).
    /// </summary>
    public void OnServerCaptureStarted()
    {
        // Clear any previous state
        LastCapturedImage = null;
        LastCapturedImageUrl = null;
        ErrorMessage = null;
        TransitionTo(PhotoboothState.Capturing);
    }

    /// <summary>
    /// Called when server completes a capture.
    /// </summary>
    public void OnServerCaptureCompleted(CaptureResponse result)
    {
        LastCapturedImage = result.FileName;
        LastCapturedImageUrl = result.ImageUrl;
        TransitionTo(PhotoboothState.Result);
    }

    /// <summary>
    /// Called when server capture fails.
    /// </summary>
    public void OnServerCaptureFailed(string error)
    {
        ErrorMessage = error;
        TransitionTo(PhotoboothState.Error);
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
