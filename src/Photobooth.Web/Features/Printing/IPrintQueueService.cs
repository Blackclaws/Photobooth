using Photobooth.Shared;

namespace Photobooth.Web.Features.Printing;

/// <summary>
/// Service for tracking print job queue state.
/// </summary>
public interface IPrintQueueService
{
    /// <summary>
    /// All jobs currently being tracked (non-completed).
    /// </summary>
    IReadOnlyList<PrintJobInfo> ActiveJobs { get; }

    /// <summary>
    /// Register a new print job submission.
    /// </summary>
    /// <param name="fileName">The file name being printed.</param>
    /// <returns>The created job info with tracking ID.</returns>
    PrintJobInfo RegisterJob(string fileName);

    /// <summary>
    /// Update job with CUPS job ID once discovered in lpstat.
    /// </summary>
    /// <param name="trackingId">Our internal tracking ID.</param>
    /// <param name="cupsJobId">The CUPS job ID from lpstat.</param>
    void AssociateCupsJob(string trackingId, string cupsJobId);

    /// <summary>
    /// Update job status.
    /// </summary>
    /// <param name="trackingId">Our internal tracking ID.</param>
    /// <param name="status">The new status.</param>
    /// <param name="message">Optional status message.</param>
    void UpdateJobStatus(string trackingId, PrintJobStatus status, string? message = null);

    /// <summary>
    /// Mark job as completed and remove from active tracking.
    /// </summary>
    /// <param name="trackingId">Our internal tracking ID.</param>
    /// <param name="success">Whether the job completed successfully.</param>
    void CompleteJob(string trackingId, bool success);

    /// <summary>
    /// Cancel a print job.
    /// </summary>
    /// <param name="trackingId">Our internal tracking ID.</param>
    /// <returns>True if cancellation was initiated successfully.</returns>
    Task<bool> CancelJobAsync(string trackingId);

    /// <summary>
    /// Import an existing CUPS job discovered on startup.
    /// </summary>
    /// <param name="cupsJobId">The CUPS job ID from lpstat.</param>
    void ImportCupsJob(string cupsJobId);

    /// <summary>
    /// Fired when queue state changes.
    /// </summary>
    event Action<PrintQueueUpdate>? QueueUpdated;
}
