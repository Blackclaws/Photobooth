using Microsoft.AspNetCore.SignalR.Client;
using Photobooth.Shared;

namespace Photobooth.Client.Services;

/// <summary>
/// Client-side service for receiving capture events from the server (footpedal).
/// </summary>
public sealed class CaptureSignalService : IAsyncDisposable
{
    private HubConnection? _hubConnection;
    private readonly string _baseAddress;

    /// <summary>
    /// Raised when server starts a capture (footpedal pressed).
    /// </summary>
    public event Action? CaptureStarted;

    /// <summary>
    /// Raised when server completes a capture with result.
    /// </summary>
    public event Action<CaptureResponse>? CaptureCompleted;

    /// <summary>
    /// Raised when server capture fails.
    /// </summary>
    public event Action<string>? CaptureFailed;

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
        Console.WriteLine($"[CaptureSignal] Connecting to {hubUrl}");

        _hubConnection = new HubConnectionBuilder()
            .WithUrl(hubUrl)
            .WithAutomaticReconnect()
            .Build();

        _hubConnection.On("CaptureStarted", () =>
        {
            Console.WriteLine("[CaptureSignal] Received CaptureStarted");
            CaptureStarted?.Invoke();
        });

        _hubConnection.On<CaptureResponse>("CaptureCompleted", result =>
        {
            Console.WriteLine($"[CaptureSignal] Received CaptureCompleted: {result.FileName}");
            CaptureCompleted?.Invoke(result);
        });

        _hubConnection.On<string>("CaptureFailed", error =>
        {
            Console.WriteLine($"[CaptureSignal] Received CaptureFailed: {error}");
            CaptureFailed?.Invoke(error);
        });

        try
        {
            await _hubConnection.StartAsync();
            Console.WriteLine("[CaptureSignal] Connected successfully");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CaptureSignal] Connection failed: {ex.Message}");
            throw;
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
