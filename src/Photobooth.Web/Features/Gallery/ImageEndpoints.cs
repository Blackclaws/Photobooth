using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Images;

namespace Photobooth.Web.Features.Gallery;

/// <summary>
/// API endpoints for serving captured images and thumbnails.
/// </summary>
public static class ImageEndpoints
{
    public static void MapImageEndpoints(this WebApplication app)
    {
        app.MapGet("/api/images/{fileName}", ServeImage)
            .WithName("GetImage")
            .AllowAnonymous();

        app.MapGet("/api/thumbs/{fileName}", ServeThumbnail)
            .WithName("GetThumbnail")
            .AllowAnonymous();

        app.MapGet("/api/display/{fileName}", ServeDisplay)
            .WithName("GetDisplay")
            .AllowAnonymous();
    }

    private static IResult ServeImage(
        string fileName,
        IOptions<PhotoboothOptions> options,
        ILogger<Program> logger)
    {
        return ServeFile(fileName, options.Value.ImagesDirectory, logger);
    }

    private static IResult ServeThumbnail(
        string fileName,
        IOptions<PhotoboothOptions> options,
        ILogger<Program> logger)
    {
        return ServeFile(fileName, options.Value.ThumbsDirectory, logger);
    }

    private static async Task<IResult> ServeDisplay(
        string fileName,
        IOptions<PhotoboothOptions> options,
        IImageService imageService,
        ILogger<Program> logger)
    {
        // Sanitize filename to prevent path traversal
        var sanitizedName = Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(sanitizedName) || sanitizedName != fileName)
        {
            logger.LogWarning("Invalid filename requested: {FileName}", fileName);
            return Results.BadRequest("Invalid filename");
        }

        var opts = options.Value;
        var displayPath = Path.GetFullPath(Path.Combine(opts.DisplaysDirectory, sanitizedName));

        // Generate on-the-fly if display image doesn't exist
        if (!File.Exists(displayPath))
        {
            var sourcePath = Path.GetFullPath(Path.Combine(opts.ImagesDirectory, sanitizedName));
            if (!File.Exists(sourcePath))
            {
                logger.LogDebug("Source image not found: {FilePath}", sourcePath);
                return Results.NotFound();
            }

            logger.LogInformation("Generating display image on-the-fly for {FileName}", sanitizedName);
            await imageService.GenerateDisplayImageAsync(sourcePath, opts.DisplayWidth);
        }

        return Results.File(File.OpenRead(displayPath), "image/jpeg", enableRangeProcessing: true);
    }

    private static IResult ServeFile(string fileName, string directory, ILogger logger)
    {
        // Sanitize filename to prevent path traversal
        var sanitizedName = Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(sanitizedName) || sanitizedName != fileName)
        {
            logger.LogWarning("Invalid filename requested: {FileName}", fileName);
            return Results.BadRequest("Invalid filename");
        }

        // Get absolute path
        var filePath = Path.GetFullPath(Path.Combine(directory, sanitizedName));

        if (!File.Exists(filePath))
        {
            logger.LogDebug("File not found: {FilePath}", filePath);
            return Results.NotFound();
        }

        var contentType = Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };

        // Use PhysicalFile for absolute paths
        return Results.File(File.OpenRead(filePath), contentType, enableRangeProcessing: true);
    }
}
