namespace Photobooth.Shared;

/// <summary>
/// Represents a print job in the queue.
/// </summary>
public sealed record PrintJobInfo
{
    /// <summary>
    /// Internal tracking ID (correlation ID for matching with CUPS).
    /// </summary>
    public required string TrackingId { get; init; }

    /// <summary>
    /// CUPS job ID (e.g., "Canon_SELPHY_CP1500-123").
    /// </summary>
    public string? CupsJobId { get; init; }

    /// <summary>
    /// File name being printed.
    /// </summary>
    public required string FileName { get; init; }

    /// <summary>
    /// Current status of the job.
    /// </summary>
    public required PrintJobStatus Status { get; init; }

    /// <summary>
    /// When the print was submitted.
    /// </summary>
    public required DateTimeOffset SubmittedAt { get; init; }

    /// <summary>
    /// Human-readable status message.
    /// </summary>
    public string? StatusMessage { get; init; }
}

/// <summary>
/// Status of a print job.
/// </summary>
public enum PrintJobStatus
{
    /// <summary>Job submitted but not yet visible in CUPS queue.</summary>
    Submitted,

    /// <summary>Job is in the CUPS queue waiting to print.</summary>
    Queued,

    /// <summary>Job is currently printing.</summary>
    Printing,

    /// <summary>Job completed successfully.</summary>
    Completed,

    /// <summary>Job failed or was cancelled.</summary>
    Failed
}

/// <summary>
/// Print queue update event sent via SignalR.
/// </summary>
public sealed record PrintQueueUpdate
{
    /// <summary>
    /// Type of update.
    /// </summary>
    public required PrintQueueUpdateType Type { get; init; }

    /// <summary>
    /// The affected job.
    /// </summary>
    public required PrintJobInfo Job { get; init; }
}

/// <summary>
/// Type of print queue update.
/// </summary>
public enum PrintQueueUpdateType
{
    /// <summary>A new job was added to the queue.</summary>
    Added,

    /// <summary>An existing job's status changed.</summary>
    StatusChanged,

    /// <summary>A job was removed (completed or failed).</summary>
    Removed
}
