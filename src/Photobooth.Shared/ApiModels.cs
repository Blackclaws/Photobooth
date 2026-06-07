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
}
