using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.Matting;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using ImageInfo = Photobooth.Shared.ImageInfo;

namespace Photobooth.Web.Features.Backgrounds;

public static class BackgroundEndpoints
{
    public static void MapBackgroundEndpoints(this WebApplication app)
    {
        app.MapGet("/api/backgrounds", (IBackgroundCatalog catalog) => Results.Ok(catalog.List()))
           .AllowAnonymous();

        app.MapGet("/api/backgrounds/{id}", (string id, IBackgroundCatalog catalog) =>
        {
            var path = catalog.ResolveFullPath(id);
            return path is null
                ? Results.NotFound()
                : Results.File(File.OpenRead(path), ContentType(path), enableRangeProcessing: true);
        }).AllowAnonymous();

        app.MapGet("/api/backgrounds/{id}/thumb", async (string id, IBackgroundCatalog catalog) =>
        {
            var path = catalog.ResolveFullPath(id);
            if (path is null) return Results.NotFound();
            using var img = await Image.LoadAsync(path);
            if (img.Width > 320) img.Mutate(c => c.Resize(320, 0));
            var ms = new MemoryStream();
            await img.SaveAsJpegAsync(ms);
            ms.Position = 0;
            return Results.File(ms, "image/jpeg");
        }).AllowAnonymous();

        app.MapPost("/api/images/{fileName}/background",
            async (string fileName, ApplyBackgroundRequest req, ICompositingService compositing,
                   IOptions<PhotoboothOptions> opts, IBackgroundSelectionStore store) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName || ImageVariants.IsComposite(fileName)) return Results.BadRequest("Invalid filename");
            var settings = req.Harmonization ?? opts.Value.Harmonization.ToSettings();
            await compositing.ApplyAsync(fileName, req.BackgroundId, settings);
            return Results.Ok(BuildInfo(fileName, opts.Value, store));
        }).AllowAnonymous();

        app.MapPost("/api/images/{fileName}/background/preview",
            async (string fileName, ApplyBackgroundRequest req, ICompositingService compositing,
                   IOptions<PhotoboothOptions> opts) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName || ImageVariants.IsComposite(fileName)) return Results.BadRequest("Invalid filename");
            var settings = req.Harmonization ?? opts.Value.Harmonization.ToSettings();
            var bytes = await compositing.PreviewAsync(fileName, req.BackgroundId, settings, maxWidth: 720);
            return Results.File(bytes, "image/jpeg");
        }).AllowAnonymous();

        app.MapDelete("/api/images/{fileName}/background",
            async (string fileName, ICompositingService compositing, IOptions<PhotoboothOptions> opts, IBackgroundSelectionStore store) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName) return Results.BadRequest("Invalid filename");
            await compositing.RemoveAsync(fileName);
            return Results.Ok(BuildInfo(fileName, opts.Value, store));
        }).AllowAnonymous();

        app.MapGet("/api/images/{fileName}/matte/status", (string fileName, IMatteService matte) =>
        {
            var sanitized = Path.GetFileName(fileName);
            if (sanitized != fileName) return Results.BadRequest("Invalid filename");
            return Results.Ok(new MatteStatusResponse { Status = matte.GetStatus(fileName).ToString().ToLowerInvariant() });
        }).AllowAnonymous();
    }

    private static ImageInfo BuildInfo(string baseFile, PhotoboothOptions opts, IBackgroundSelectionStore store)
    {
        var effective = ImageVariants.EffectiveFileName(baseFile, opts.ImagesDirectory);
        var hasBg = effective != baseFile;
        return new ImageInfo
        {
            FileName = baseFile,
            CapturedAt = ImageMetadata.FromFileName(baseFile).CapturedAt,
            ImageUrl = $"/api/images/{effective}",
            ThumbnailUrl = $"/api/thumbs/{effective}",
            DisplayUrl = $"/api/display/{effective}",
            HasBackground = hasBg,
            AppliedBackgroundId = hasBg ? store.Read(baseFile) : null,
            Harmonization = hasBg ? store.ReadSettings(baseFile) : null,
        };
    }

    private static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };
}
