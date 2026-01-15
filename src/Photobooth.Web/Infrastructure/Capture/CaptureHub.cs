using Microsoft.AspNetCore.SignalR;

namespace Photobooth.Web.Infrastructure.Capture;

/// <summary>
/// SignalR hub for pushing capture triggers to connected clients.
/// Used by footpedal and other server-initiated capture sources.
/// </summary>
public sealed class CaptureHub : Hub
{
    // Hub is primarily used for server-to-client push via IHubContext.
    // Client methods can be added here if needed for future features.
}
