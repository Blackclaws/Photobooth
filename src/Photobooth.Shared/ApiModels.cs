namespace Photobooth.Shared;

/// <summary>
/// Response from the capture endpoint.
/// </summary>
public sealed record CaptureResponse
{
    public required bool Success { get; init; }
    public string? FileName { get; init; }
    public string? ImageUrl { get; init; }
    public string? ErrorMessage { get; init; }

    public static CaptureResponse Ok(string fileName, string imageUrl) =>
        new() { Success = true, FileName = fileName, ImageUrl = imageUrl };

    public static CaptureResponse Failure(string error) =>
        new() { Success = false, ErrorMessage = error };
}

/// <summary>
/// Response from the print endpoint.
/// </summary>
public sealed record PrintResponse
{
    public required bool Success { get; init; }
    public string? ErrorMessage { get; init; }

    public static PrintResponse Ok() => new() { Success = true };
    public static PrintResponse Failure(string error) => new() { Success = false, ErrorMessage = error };
}

/// <summary>
/// Response containing gallery images.
/// </summary>
public sealed record GalleryResponse
{
    public required IReadOnlyList<ImageInfo> Images { get; init; }
}

/// <summary>
/// Client configuration from server.
/// </summary>
public sealed record ClientConfig
{
    public required string EventTitle { get; init; }
    public required string EventSubtitle { get; init; }
    public required int CountdownSeconds { get; init; }
    public required bool EnablePrint { get; init; }
    public required bool EnableQr { get; init; }
    public required bool EnableDelete { get; init; }
    public required bool EnableLiveView { get; init; }
    public required int AutoResetTimeoutSeconds { get; init; }
    public required string Language { get; init; }
    public bool EnableBackgrounds { get; init; }
    public HarmonizationSettings HarmonizationDefaults { get; init; } = new();
}

/// <summary>A selectable backdrop image.</summary>
public sealed record BackgroundInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ThumbnailUrl { get; init; }
}

/// <summary>Foreground/background harmonization controls applied during compositing.</summary>
public sealed record HarmonizationSettings
{
    /// <summary>Master switch; when false, compositing is a plain alpha blend.</summary>
    public bool Enabled { get; init; } = true;
    public bool LightWrap { get; init; } = true;
    /// <summary>0..1.</summary>
    public double LightWrapStrength { get; init; } = 0.5;
    public bool ColorMatch { get; init; } = true;
    /// <summary>0..1.</summary>
    public double ColorMatchStrength { get; init; } = 0.5;
}

/// <summary>Request body for applying a backdrop to a captured photo.</summary>
public sealed record ApplyBackgroundRequest
{
    public required string BackgroundId { get; init; }
    /// <summary>Null means "use server defaults".</summary>
    public HarmonizationSettings? Harmonization { get; init; }
}

/// <summary>Matte computation status: none | processing | ready | failed.</summary>
public sealed record MatteStatusResponse
{
    public required string Status { get; init; }
}
