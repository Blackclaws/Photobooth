using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.SignalR;

namespace Photobooth.Web.Infrastructure.LiveView;

/// <summary>
/// SignalR hub for streaming live view frames to clients.
/// </summary>
public sealed class LiveViewHub : Hub
{
    private readonly ILiveViewService _liveViewService;
    private readonly ILogger<LiveViewHub> _logger;

    public LiveViewHub(
        ILiveViewService liveViewService,
        ILogger<LiveViewHub> logger)
    {
        _liveViewService = liveViewService;
        _logger = logger;
    }

    /// <summary>
    /// Streams JPEG frames to the client.
    /// </summary>
    public async IAsyncEnumerable<byte[]> StreamFrames(
        [EnumeratorCancellation] CancellationToken ct)
    {
        _logger.LogInformation("Client {ConnectionId} started streaming frames", Context.ConnectionId);

        var frameCount = 0;

        try
        {
            await foreach (var frame in _liveViewService.GetFramesAsync(ct))
            {
                frameCount++;
                if (frameCount == 1)
                {
                    _logger.LogInformation("Sending first frame to client {ConnectionId} ({Size} bytes)",
                        Context.ConnectionId, frame.Length);
                }

                yield return frame;
            }
        }
        finally
        {
            _logger.LogInformation("Client {ConnectionId} stopped streaming (sent {Count} frames)",
                Context.ConnectionId, frameCount);
        }
    }

    /// <summary>
    /// Starts the live view service. No-op - lifecycle managed by orchestrator.
    /// Kept for client compatibility.
    /// </summary>
    public Task StartLiveView()
    {
        _logger.LogDebug("Client {ConnectionId} requested live view start (managed by orchestrator)", Context.ConnectionId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops the live view service. No-op - lifecycle managed by orchestrator.
    /// Kept for client compatibility.
    /// </summary>
    public Task StopLiveView()
    {
        _logger.LogDebug("Client {ConnectionId} requested live view stop (managed by orchestrator)", Context.ConnectionId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Gets whether live view is currently streaming.
    /// </summary>
    public bool IsStreaming()
    {
        return _liveViewService.IsStreaming;
    }

    public override Task OnConnectedAsync()
    {
        _logger.LogInformation("Client {ConnectionId} connected to LiveViewHub", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (exception is not null)
        {
            _logger.LogWarning(exception, "Client {ConnectionId} disconnected with error", Context.ConnectionId);
        }
        else
        {
            _logger.LogInformation("Client {ConnectionId} disconnected", Context.ConnectionId);
        }

        return base.OnDisconnectedAsync(exception);
    }
}
