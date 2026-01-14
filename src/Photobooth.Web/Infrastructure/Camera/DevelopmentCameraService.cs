using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Photobooth.Web.Infrastructure.Camera;

/// <summary>
/// Mock camera service for development and testing without a real camera.
/// </summary>
public sealed class DevelopmentCameraService : ICameraService
{
    private readonly ILogger<DevelopmentCameraService> _logger;

    public DevelopmentCameraService(ILogger<DevelopmentCameraService> logger)
    {
        _logger = logger;
    }

    public bool SupportsLiveView => false; // Dev mode doesn't support live view

    public async Task<CaptureResult> CaptureAsync(CancellationToken ct = default)
    {
        _logger.LogInformation("[DEV] Simulating capture...");

        // Simulate capture delay
        await Task.Delay(1000, ct);

        // Create a placeholder image file
        var fileName = $"{DateTime.Now:yyyyMMdd_HHmmss}.jpg";
        var filePath = Path.Combine(Directory.GetCurrentDirectory(), fileName);

        // Generate a simple placeholder JPEG (solid color)
        await CreatePlaceholderImageAsync(filePath, ct);

        _logger.LogInformation("[DEV] Capture simulated: {Path}", filePath);
        return CaptureResult.Ok(filePath);
    }

    private static async Task CreatePlaceholderImageAsync(string filePath, CancellationToken ct)
    {
        // Create a simple placeholder image using ImageSharp
        using var image = new Image<Rgba32>(800, 600);

        // Fill with a random color
        var random = new Random();
        var color = new Rgba32(
            (byte)random.Next(100, 200),
            (byte)random.Next(100, 200),
            (byte)random.Next(100, 200),
            255);

        image.Mutate(ctx => ctx.BackgroundColor(Color.FromPixel(color)));

        await image.SaveAsJpegAsync(filePath, ct);
    }
}
