using Microsoft.AspNetCore.SignalR.Client;

namespace Photobooth.Client.Services;

/// <summary>
/// Client-side service for receiving capture triggers from the server (footpedal).
/// </summary>
public sealed class CaptureSignalService : IAsyncDisposable
{
    private HubConnection? _hubConnection;
    private readonly string _baseAddress;

    /// <summary>
    /// Raised when server requests immediate capture.
    /// </summary>
    public event Func<Task>? CaptureRequested;

    /// <summary>
    /// Whether connected to the hub.
    /// </summary>
    public bool IsConnected => _hubConnection?.State == HubConnectionState.Connected;

    public CaptureSignalService(HttpClient http)
    {
        _baseAddress = http.BaseAddress?.ToString() ?? "";
    }

    public async Task ConnectAsync()
    {
        if (_hubConnection is not null)
            return;

        var hubUrl = _baseAddress.TrimEnd('/') + "/capturehub";

        _hubConnection = new HubConnectionBuilder()
            .WithUrl(hubUrl)
            .WithAutomaticReconnect()
            .Build();

        _hubConnection.On("TriggerCapture", OnTriggerCapture);

        await _hubConnection.StartAsync();
    }

    private async Task OnTriggerCapture()
    {
        if (CaptureRequested is not null)
        {
            await CaptureRequested.Invoke();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_hubConnection is not null)
        {
            await _hubConnection.DisposeAsync();
        }
    }
}
