using Microsoft.AspNetCore.SignalR;
using Photobooth.Shared;
using Photobooth.Web.Infrastructure.Platform;

namespace Photobooth.Web.Features.Printing;

/// <summary>
/// Background service that monitors CUPS print queue via lpstat.
/// </summary>
public sealed class PrintQueueMonitorService : BackgroundService
{
    private readonly IPrintQueueService _queueService;
    private readonly IPlatformService _platform;
    private readonly IHubContext<PrintQueueHub> _hubContext;
    private readonly ILogger<PrintQueueMonitorService> _logger;
    private readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(2);
    private readonly TimeSpan _submittedTimeout = TimeSpan.FromSeconds(10);

    public PrintQueueMonitorService(
        IPrintQueueService queueService,
        IPlatformService platform,
        IHubContext<PrintQueueHub> hubContext,
        ILogger<PrintQueueMonitorService> logger)
    {
        _queueService = queueService;
        _platform = platform;
        _hubContext = hubContext;
        _logger = logger;

        // Subscribe to queue changes to broadcast via SignalR
        _queueService.QueueUpdated += OnQueueUpdated;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Print queue monitor started");

        // Import any existing CUPS jobs on startup
        await ImportExistingCupsJobsAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollCupsQueueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error polling CUPS queue");
            }

            await Task.Delay(_pollInterval, stoppingToken);
        }

        _logger.LogInformation("Print queue monitor stopped");
    }

    private async Task ImportExistingCupsJobsAsync(CancellationToken ct)
    {
        try
        {
            var result = await _platform.ExecuteCommandAsync("lpstat -o 2>/dev/null || true", ct: ct);
            var cupsJobs = ParseLpstatOutput(result.Output);

            if (cupsJobs.Count > 0)
            {
                _logger.LogInformation("Found {Count} existing CUPS job(s) on startup", cupsJobs.Count);

                foreach (var cupsJob in cupsJobs)
                {
                    _queueService.ImportCupsJob(cupsJob.JobId);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to import existing CUPS jobs on startup");
        }
    }

    private async Task PollCupsQueueAsync(CancellationToken ct)
    {
        // Get active CUPS jobs: lpstat -o
        // Output format: "printer-jobid user size date"
        // Example: "Canon_SELPHY_CP1500-3 felix 1024 Mon 10 Jan 2025 15:30:00"
        var result = await _platform.ExecuteCommandAsync("lpstat -o 2>/dev/null || true", ct: ct);

        var cupsJobs = ParseLpstatOutput(result.Output);
        var activeJobs = _queueService.ActiveJobs;

        foreach (var job in activeJobs)
        {
            if (job.Status == PrintJobStatus.Submitted)
            {
                // Look for newly appearing job in CUPS queue
                var cupsJob = FindMatchingCupsJob(job, cupsJobs);
                if (cupsJob is not null)
                {
                    _queueService.AssociateCupsJob(job.TrackingId, cupsJob.JobId);
                    _queueService.UpdateJobStatus(job.TrackingId, PrintJobStatus.Queued);
                }
                else if (DateTimeOffset.UtcNow - job.SubmittedAt > _submittedTimeout)
                {
                    // Job never appeared in queue - likely already completed (fast printer)
                    // or the lp command returned success but didn't actually queue
                    _logger.LogDebug("Job {TrackingId} never appeared in CUPS queue, marking complete",
                        job.TrackingId);
                    _queueService.CompleteJob(job.TrackingId, success: true);
                }
            }
            else if (job.CupsJobId is not null)
            {
                // Check if job is still in queue
                var cupsJob = cupsJobs.FirstOrDefault(c => c.JobId == job.CupsJobId);
                if (cupsJob is null)
                {
                    // Job disappeared from queue = completed
                    _logger.LogDebug("Job {TrackingId} (CUPS: {CupsJobId}) no longer in queue, marking complete",
                        job.TrackingId, job.CupsJobId);
                    _queueService.CompleteJob(job.TrackingId, success: true);
                }
            }
        }
    }

    private static List<CupsJobInfo> ParseLpstatOutput(string output)
    {
        var jobs = new List<CupsJobInfo>();

        if (string.IsNullOrWhiteSpace(output))
            return jobs;

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                jobs.Add(new CupsJobInfo
                {
                    JobId = parts[0],
                    User = parts[1]
                });
            }
        }

        return jobs;
    }

    private static CupsJobInfo? FindMatchingCupsJob(PrintJobInfo job, List<CupsJobInfo> cupsJobs)
    {
        // Simple heuristic: take the newest CUPS job if we have unassociated jobs.
        // This works well when there's typically only one photobooth running.
        // For more robust matching, we could parse the lp command output for job ID.
        return cupsJobs.LastOrDefault();
    }

    private async void OnQueueUpdated(PrintQueueUpdate update)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("PrintQueueUpdated", update);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to broadcast queue update");
        }
    }

    private sealed record CupsJobInfo
    {
        public required string JobId { get; init; }
        public required string User { get; init; }
    }
}
