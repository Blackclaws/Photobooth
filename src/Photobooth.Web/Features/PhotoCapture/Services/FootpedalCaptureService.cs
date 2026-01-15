using Microsoft.AspNetCore.SignalR;
using Photobooth.Shared;
using Photobooth.Web.Infrastructure.Camera;
using Photobooth.Web.Infrastructure.Capture;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Input;
using Photobooth.Web.Infrastructure.LiveView;

namespace Photobooth.Web.Features.PhotoCapture.Services;

/// <summary>
/// Hosted service that performs capture when footpedal is pressed
/// and broadcasts the result to all connected clients.
/// </summary>
public sealed class FootpedalCaptureService : IHostedService
{
    private readonly IFootpedalService _footpedal;
    private readonly ICameraService _camera;
    private readonly ILiveViewService _liveView;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<CaptureHub> _hubContext;
    private readonly ILogger<FootpedalCaptureService> _logger;

    private volatile bool _isCapturing;

    public FootpedalCaptureService(
        IFootpedalService footpedal,
        ICameraService camera,
        ILiveViewService liveView,
        IServiceScopeFactory scopeFactory,
        IHubContext<CaptureHub> hubContext,
        ILogger<FootpedalCaptureService> logger)
    {
        _footpedal = footpedal;
        _camera = camera;
        _liveView = liveView;
        _scopeFactory = scopeFactory;
        _hubContext = hubContext;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _footpedal.CaptureTriggered += OnCaptureTriggered;
        _logger.LogInformation("Footpedal capture service started");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _footpedal.CaptureTriggered -= OnCaptureTriggered;
        _logger.LogInformation("Footpedal capture service stopped");
        return Task.CompletedTask;
    }

    private async void OnCaptureTriggered(object? sender, EventArgs e)
    {
        if (_isCapturing)
        {
            _logger.LogDebug("Footpedal press ignored - capture already in progress");
            return;
        }

        _isCapturing = true;

        try
        {
            _logger.LogInformation("Footpedal: Starting capture");

            // Notify clients that capture is starting
            _logger.LogDebug("Footpedal: Broadcasting CaptureStarted to clients");
            await _hubContext.Clients.All.SendAsync("CaptureStarted");

            // Pause live view for capture
            await _liveView.PauseAsync(CancellationToken.None);

            try
            {
                // Perform capture
                var result = await _camera.CaptureAsync(CancellationToken.None);

                if (!result.Success)
                {
                    _logger.LogError("Footpedal: Capture failed: {Error}", result.ErrorMessage);
                    await _hubContext.Clients.All.SendAsync("CaptureFailed", result.ErrorMessage ?? "Capture failed");
                    return;
                }

                // Process image (move files, generate thumbnail)
                // Use scope for scoped IImageService
                await using var scope = _scopeFactory.CreateAsyncScope();
                var imageService = scope.ServiceProvider.GetRequiredService<IImageService>();
                var metadata = await imageService.ProcessCapturedImageAsync(
                    result.JpegPath!,
                    result.RawPath);

                _logger.LogInformation("Footpedal: Capture successful: {FileName}", metadata.FileName);

                var imageUrl = $"/api/images/{metadata.FileName}";

                // Broadcast result to all clients
                _logger.LogInformation("Footpedal: Broadcasting CaptureCompleted to clients - {FileName}", metadata.FileName);
                await _hubContext.Clients.All.SendAsync("CaptureCompleted", new CaptureResponse
                {
                    Success = true,
                    FileName = metadata.FileName,
                    ImageUrl = imageUrl
                });
            }
            finally
            {
                // Always resume live view
                await _liveView.ResumeAsync(CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Footpedal: Capture failed with exception");
            await _hubContext.Clients.All.SendAsync("CaptureFailed", "Capture failed. Please try again.");
        }
        finally
        {
            _isCapturing = false;
        }
    }
}
