using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Platform;

namespace Photobooth.Web.Features.Printing;

/// <summary>
/// Service for printing images using system print commands.
/// </summary>
public sealed class PrintService : IPrintService
{
    private readonly PhotoboothOptions _photoboothOptions;
    private readonly PrintOptions _printOptions;
    private readonly IPlatformService _platform;
    private readonly ILogger<PrintService> _logger;

    public PrintService(
        IOptions<PhotoboothOptions> photoboothOptions,
        IOptions<PrintOptions> printOptions,
        IPlatformService platform,
        ILogger<PrintService> logger)
    {
        _photoboothOptions = photoboothOptions.Value;
        _printOptions = printOptions.Value;
        _platform = platform;
        _logger = logger;
    }

    public async Task<PrintResult> PrintAsync(string imageFileName, CancellationToken ct = default)
    {
        var imagePath = Path.Combine(_photoboothOptions.ImagesDirectory, imageFileName);

        if (!File.Exists(imagePath))
        {
            _logger.LogWarning("Image not found for printing: {Path}", imagePath);
            return PrintResult.Failure($"Image not found: {imageFileName}");
        }

        _logger.LogInformation("Printing image: {Path}", imagePath);

        // Format the print command with the image path
        var command = string.Format(_printOptions.Command, imagePath);

        var result = await _platform.ExecuteCommandAsync(command, ct: ct);

        if (result.Success)
        {
            _logger.LogInformation("Print job submitted successfully for: {FileName}", imageFileName);
            return PrintResult.Ok();
        }

        _logger.LogError("Print failed: {Error}", result.Error);
        return PrintResult.Failure(result.Error);
    }
}
