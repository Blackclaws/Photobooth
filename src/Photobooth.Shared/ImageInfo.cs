namespace Photobooth.Shared;

/// <summary>
/// Information about a captured image.
/// </summary>
public sealed record ImageInfo
{
    public required string FileName { get; init; }
    public required DateTime CapturedAt { get; init; }
    public required string ImageUrl { get; init; }
    public required string ThumbnailUrl { get; init; }
    public required string DisplayUrl { get; init; }
    public bool HasBackground { get; init; }
    public string? AppliedBackgroundId { get; init; }
    public HarmonizationSettings? Harmonization { get; init; }
}
