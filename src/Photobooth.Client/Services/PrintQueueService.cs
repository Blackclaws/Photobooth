using Microsoft.AspNetCore.SignalR.Client;
using Photobooth.Shared;

namespace Photobooth.Client.Services;

/// <summary>
/// Client-side service for print queue state and SignalR connection.
/// </summary>
public sealed class PrintQueueService : IAsyncDisposable
{
    private HubConnection? _hubConnection;
    private readonly string _baseAddress;
    private readonly List<PrintJobInfo> _jobs = [];
    private readonly object _lock = new();

    public PrintQueueService(HttpClient http)
    {
        _baseAddress = http.BaseAddress?.ToString() ?? "";
    }

    /// <summary>
    /// Current active jobs (non-completed).
    /// </summary>
    public IReadOnlyList<PrintJobInfo> ActiveJobs
    {
        get
        {
            lock (_lock)
            {
                return _jobs
                    .Where(j => j.Status is not (PrintJobStatus.Completed or PrintJobStatus.Failed))
                    .ToList();
            }
        }
    }

    /// <summary>
    /// Fired when queue state changes.
    /// </summary>
    public event Action? QueueChanged;

    /// <summary>
    /// Fired when a job status changes (for toast notifications).
    /// </summary>
    public event Action<PrintQueueUpdate>? JobUpdated;

    /// <summary>
    /// Whether connected to the hub.
    /// </summary>
    public bool IsConnected => _hubConnection?.State == HubConnectionState.Connected;

    public async Task ConnectAsync()
    {
        if (_hubConnection is not null)
            return;

        var hubUrl = _baseAddress.TrimEnd('/') + "/printqueuehub";

        _hubConnection = new HubConnectionBuilder()
            .WithUrl(hubUrl)
            .WithAutomaticReconnect()
            .Build();

        _hubConnection.On<PrintQueueUpdate>("PrintQueueUpdated", OnQueueUpdated);
        _hubConnection.Reconnected += OnReconnected;

        await _hubConnection.StartAsync();
        await LoadInitialQueueAsync();
    }

    private async Task OnReconnected(string? connectionId)
    {
        await LoadInitialQueueAsync();
    }

    private async Task LoadInitialQueueAsync()
    {
        if (_hubConnection is null) return;

        var jobs = await _hubConnection.InvokeAsync<List<PrintJobInfo>>("GetCurrentQueue");

        lock (_lock)
        {
            _jobs.Clear();
            _jobs.AddRange(jobs);
        }

        QueueChanged?.Invoke();
    }

    private void OnQueueUpdated(PrintQueueUpdate update)
    {
        lock (_lock)
        {
            var existing = _jobs.FindIndex(j => j.TrackingId == update.Job.TrackingId);

            switch (update.Type)
            {
                case PrintQueueUpdateType.Added:
                    if (existing < 0)
                        _jobs.Add(update.Job);
                    break;

                case PrintQueueUpdateType.StatusChanged:
                    if (existing >= 0)
                        _jobs[existing] = update.Job;
                    else
                        _jobs.Add(update.Job);
                    break;

                case PrintQueueUpdateType.Removed:
                    if (existing >= 0)
                        _jobs[existing] = update.Job;
                    // Keep in list briefly for UI feedback, then remove
                    _ = Task.Delay(3000).ContinueWith(_ =>
                    {
                        lock (_lock)
                        {
                            _jobs.RemoveAll(j => j.TrackingId == update.Job.TrackingId);
                        }
                        QueueChanged?.Invoke();
                    });
                    break;
            }
        }

        QueueChanged?.Invoke();
        JobUpdated?.Invoke(update);
    }

    public async ValueTask DisposeAsync()
    {
        if (_hubConnection is not null)
        {
            await _hubConnection.DisposeAsync();
        }
    }
}
