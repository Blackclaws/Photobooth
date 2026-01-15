using Microsoft.AspNetCore.SignalR;
using Photobooth.Web.Infrastructure.Capture;
using Photobooth.Web.Infrastructure.Input;

namespace Photobooth.Web.Features.PhotoCapture.Services;

/// <summary>
/// Hosted service that wires footpedal events to SignalR broadcasts.
/// </summary>
public sealed class FootpedalCaptureService : IHostedService
{
    private readonly IFootpedalService _footpedal;
    private readonly IHubContext<CaptureHub> _hubContext;
    private readonly ILogger<FootpedalCaptureService> _logger;

    public FootpedalCaptureService(
        IFootpedalService footpedal,
        IHubContext<CaptureHub> hubContext,
        ILogger<FootpedalCaptureService> logger)
    {
        _footpedal = footpedal;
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
        try
        {
            _logger.LogDebug("Broadcasting capture trigger to all clients");
            await _hubContext.Clients.All.SendAsync("TriggerCapture");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to broadcast capture trigger");
        }
    }
}
