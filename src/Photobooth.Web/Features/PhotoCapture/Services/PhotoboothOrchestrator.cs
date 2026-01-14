using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Camera;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.LiveView;
using Photobooth.Web.Infrastructure.Storage;

namespace Photobooth.Web.Features.PhotoCapture.Services;

/// <summary>
/// Orchestrates the photobooth capture workflow and state transitions.
/// </summary>
public sealed class PhotoboothOrchestrator
{
    private readonly ICameraService _camera;
    private readonly ILiveViewService _liveView;
    private readonly IImageService _imageService;
    private readonly IImageRepository _repository;
    private readonly PhotoboothOptions _options;
    private readonly ILogger<PhotoboothOrchestrator> _logger;

    /// <summary>
    /// Current state of the photobooth.
    /// </summary>
    public PhotoboothState CurrentState { get; private set; } = PhotoboothState.Start;

    /// <summary>
    /// Filename of the last captured image.
    /// </summary>
    public string? LastCapturedImage { get; private set; }

    /// <summary>
    /// Error message if capture failed.
    /// </summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>
    /// Event raised when the state changes.
    /// </summary>
    public event EventHandler<PhotoboothState>? StateChanged;

    /// <summary>
    /// Event raised when capture completes (success or failure).
    /// </summary>
    public event EventHandler<CaptureCompletedEventArgs>? CaptureCompleted;

    public PhotoboothOrchestrator(
        ICameraService camera,
        ILiveViewService liveView,
        IImageService imageService,
        IImageRepository repository,
        IOptions<PhotoboothOptions> options,
        ILogger<PhotoboothOrchestrator> logger)
    {
        _camera = camera;
        _liveView = liveView;
        _imageService = imageService;
        _repository = repository;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Starts the capture sequence (countdown → capture → result).
    /// </summary>
    public Task StartCaptureSequenceAsync()
    {
        _logger.LogInformation("Starting capture sequence");
        ErrorMessage = null;
        TransitionTo(PhotoboothState.Countdown);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Called when the countdown completes. Triggers the actual capture.
    /// </summary>
    public async Task OnCountdownCompleteAsync()
    {
        _logger.LogInformation("Countdown complete, capturing...");
        TransitionTo(PhotoboothState.Capturing);

        try
        {
            // Pause live view before capture (required for D5100)
            await _liveView.PauseAsync();

            // Perform capture
            var result = await _camera.CaptureAsync();

            // Resume live view immediately after capture
            await _liveView.ResumeAsync();

            if (!result.Success)
            {
                _logger.LogError("Capture failed: {Error}", result.ErrorMessage);
                ErrorMessage = result.ErrorMessage ?? "Capture failed";
                TransitionTo(PhotoboothState.Error);
                CaptureCompleted?.Invoke(this, new CaptureCompletedEventArgs(false, null, ErrorMessage));
                return;
            }

            // Process image (move files, generate thumbnail)
            var metadata = await _imageService.ProcessCapturedImageAsync(
                result.JpegPath!,
                result.RawPath);

            // Persist to repository
            await _repository.AddAsync(metadata.FileName);

            LastCapturedImage = metadata.FileName;
            _logger.LogInformation("Capture successful: {FileName}", metadata.FileName);

            TransitionTo(PhotoboothState.Result);
            CaptureCompleted?.Invoke(this, new CaptureCompletedEventArgs(true, metadata.FileName, null));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Capture failed with exception");
            ErrorMessage = "Something went wrong. Please try again.";
            TransitionTo(PhotoboothState.Error);
            CaptureCompleted?.Invoke(this, new CaptureCompletedEventArgs(false, null, ErrorMessage));

            // Ensure live view resumes even after error
            await _liveView.ResumeAsync();
        }
    }

    /// <summary>
    /// Resets the photobooth to the start state.
    /// </summary>
    public Task ResetAsync()
    {
        _logger.LogInformation("Resetting to start state");
        LastCapturedImage = null;
        ErrorMessage = null;
        TransitionTo(PhotoboothState.Start);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Cancels the current operation and returns to start.
    /// </summary>
    public Task CancelAsync()
    {
        _logger.LogInformation("Cancelling current operation");
        return ResetAsync();
    }

    private void TransitionTo(PhotoboothState newState)
    {
        var oldState = CurrentState;
        CurrentState = newState;
        _logger.LogDebug("State transition: {From} -> {To}", oldState, newState);
        StateChanged?.Invoke(this, newState);
    }
}

/// <summary>
/// Event args for capture completion.
/// </summary>
public sealed class CaptureCompletedEventArgs : EventArgs
{
    public bool Success { get; }
    public string? FileName { get; }
    public string? ErrorMessage { get; }

    public CaptureCompletedEventArgs(bool success, string? fileName, string? errorMessage)
    {
        Success = success;
        FileName = fileName;
        ErrorMessage = errorMessage;
    }
}
