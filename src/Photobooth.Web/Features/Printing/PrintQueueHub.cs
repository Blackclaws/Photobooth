using Microsoft.AspNetCore.SignalR;
using Photobooth.Shared;

namespace Photobooth.Web.Features.Printing;

/// <summary>
/// SignalR hub for print queue real-time updates.
/// </summary>
public sealed class PrintQueueHub : Hub
{
    private readonly IPrintQueueService _queueService;
    private readonly ILogger<PrintQueueHub> _logger;

    public PrintQueueHub(IPrintQueueService queueService, ILogger<PrintQueueHub> logger)
    {
        _queueService = queueService;
        _logger = logger;
    }

    /// <summary>
    /// Get current queue state (for initial load).
    /// </summary>
    public IReadOnlyList<PrintJobInfo> GetCurrentQueue()
    {
        return _queueService.ActiveJobs;
    }

    public override Task OnConnectedAsync()
    {
        _logger.LogDebug("Client {ConnectionId} connected to PrintQueueHub", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogDebug("Client {ConnectionId} disconnected from PrintQueueHub", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
