using Photobooth.Shared;
using Photobooth.Web.Infrastructure.Platform;

namespace Photobooth.Web.Features.Printing;

/// <summary>
/// In-memory print queue state management.
/// </summary>
public sealed class PrintQueueService : IPrintQueueService
{
    private readonly Dictionary<string, PrintJobInfo> _jobs = new();
    private readonly Lock _lock = new();
    private readonly IPlatformService _platform;
    private readonly ILogger<PrintQueueService> _logger;

    public PrintQueueService(IPlatformService platform, ILogger<PrintQueueService> logger)
    {
        _platform = platform;
        _logger = logger;
    }

    public IReadOnlyList<PrintJobInfo> ActiveJobs
    {
        get
        {
            lock (_lock)
            {
                return _jobs.Values
                    .Where(j => j.Status is not (PrintJobStatus.Completed or PrintJobStatus.Failed))
                    .OrderBy(j => j.SubmittedAt)
                    .ToList();
            }
        }
    }

    public event Action<PrintQueueUpdate>? QueueUpdated;

    public PrintJobInfo RegisterJob(string fileName)
    {
        var job = new PrintJobInfo
        {
            TrackingId = Guid.NewGuid().ToString("N")[..8],
            FileName = fileName,
            Status = PrintJobStatus.Submitted,
            SubmittedAt = DateTimeOffset.UtcNow,
            StatusMessage = "Submitting to printer..."
        };

        lock (_lock)
        {
            _jobs[job.TrackingId] = job;
        }

        _logger.LogInformation("Registered print job {TrackingId} for {FileName}",
            job.TrackingId, fileName);

        RaiseUpdate(PrintQueueUpdateType.Added, job);
        return job;
    }

    public void AssociateCupsJob(string trackingId, string cupsJobId)
    {
        lock (_lock)
        {
            if (_jobs.TryGetValue(trackingId, out var job))
            {
                var updated = job with { CupsJobId = cupsJobId };
                _jobs[trackingId] = updated;
                _logger.LogDebug("Associated tracking {TrackingId} with CUPS job {CupsJobId}",
                    trackingId, cupsJobId);
            }
        }
    }

    public void UpdateJobStatus(string trackingId, PrintJobStatus status, string? message = null)
    {
        PrintJobInfo? updated = null;

        lock (_lock)
        {
            if (_jobs.TryGetValue(trackingId, out var job))
            {
                updated = job with
                {
                    Status = status,
                    StatusMessage = message ?? GetDefaultMessage(status)
                };
                _jobs[trackingId] = updated;
            }
        }

        if (updated is not null)
        {
            _logger.LogInformation("Print job {TrackingId} status changed to {Status}",
                trackingId, status);
            RaiseUpdate(PrintQueueUpdateType.StatusChanged, updated);
        }
    }

    public void CompleteJob(string trackingId, bool success)
    {
        PrintJobInfo? job = null;

        lock (_lock)
        {
            if (_jobs.TryGetValue(trackingId, out var existing))
            {
                job = existing with
                {
                    Status = success ? PrintJobStatus.Completed : PrintJobStatus.Failed,
                    StatusMessage = success ? "Printed successfully" : "Print failed"
                };
                _jobs[trackingId] = job;
            }
        }

        if (job is not null)
        {
            _logger.LogInformation("Print job {TrackingId} completed (success={Success})",
                trackingId, success);
            RaiseUpdate(PrintQueueUpdateType.Removed, job);

            // Clean up after a delay to allow UI to show completion
            _ = Task.Delay(TimeSpan.FromSeconds(10)).ContinueWith(_ =>
            {
                lock (_lock)
                {
                    _jobs.Remove(trackingId);
                }
            });
        }
    }

    public async Task<bool> CancelJobAsync(string trackingId)
    {
        PrintJobInfo? job;

        lock (_lock)
        {
            _jobs.TryGetValue(trackingId, out job);
        }

        if (job is null)
        {
            _logger.LogWarning("Cannot cancel job {TrackingId}: not found", trackingId);
            return false;
        }

        // If we have a CUPS job ID, cancel it via the cancel command
        if (!string.IsNullOrEmpty(job.CupsJobId))
        {
            _logger.LogInformation("Cancelling CUPS job {CupsJobId} for tracking {TrackingId}",
                job.CupsJobId, trackingId);

            var result = await _platform.ExecuteCommandAsync($"cancel {job.CupsJobId}");

            if (!result.Success)
            {
                _logger.LogWarning("Failed to cancel CUPS job {CupsJobId}: {Error}",
                    job.CupsJobId, result.Error);
            }
        }

        // Mark as cancelled regardless of CUPS result
        // (job might have already printed or not yet been submitted to CUPS)
        PrintJobInfo cancelled;
        lock (_lock)
        {
            if (_jobs.TryGetValue(trackingId, out var existing))
            {
                cancelled = existing with
                {
                    Status = PrintJobStatus.Failed,
                    StatusMessage = "Cancelled"
                };
                _jobs[trackingId] = cancelled;
            }
            else
            {
                return false;
            }
        }

        _logger.LogInformation("Print job {TrackingId} cancelled", trackingId);
        RaiseUpdate(PrintQueueUpdateType.Removed, cancelled);

        // Clean up after a delay
        _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
        {
            lock (_lock)
            {
                _jobs.Remove(trackingId);
            }
        });

        return true;
    }

    public void ImportCupsJob(string cupsJobId)
    {
        // Check if we already have this CUPS job tracked
        lock (_lock)
        {
            if (_jobs.Values.Any(j => j.CupsJobId == cupsJobId))
            {
                return;
            }
        }

        // Extract filename hint from CUPS job ID (e.g., "Canon_SELPHY_CP1500-123")
        // We don't have the actual filename, so use the job ID
        var job = new PrintJobInfo
        {
            TrackingId = Guid.NewGuid().ToString("N")[..8],
            CupsJobId = cupsJobId,
            FileName = $"(CUPS job {cupsJobId})",
            Status = PrintJobStatus.Queued,
            SubmittedAt = DateTimeOffset.UtcNow,
            StatusMessage = "In queue (discovered on startup)"
        };

        lock (_lock)
        {
            _jobs[job.TrackingId] = job;
        }

        _logger.LogInformation("Imported existing CUPS job {CupsJobId} as {TrackingId}",
            cupsJobId, job.TrackingId);

        RaiseUpdate(PrintQueueUpdateType.Added, job);
    }

    private static string GetDefaultMessage(PrintJobStatus status) => status switch
    {
        PrintJobStatus.Submitted => "Submitting to printer...",
        PrintJobStatus.Queued => "Waiting in queue",
        PrintJobStatus.Printing => "Printing...",
        PrintJobStatus.Completed => "Completed",
        PrintJobStatus.Failed => "Failed",
        _ => "Unknown"
    };

    private void RaiseUpdate(PrintQueueUpdateType type, PrintJobInfo job)
    {
        QueueUpdated?.Invoke(new PrintQueueUpdate { Type = type, Job = job });
    }
}
