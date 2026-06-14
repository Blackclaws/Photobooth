using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Photobooth.Shared;
using Photobooth.Web.Configuration;
using Photobooth.Web.Features.Backgrounds;
using Photobooth.Web.Features.Printing;
using Photobooth.Web.Features.QrCode;
using Photobooth.Web.Infrastructure.Camera;
using Photobooth.Web.Infrastructure.Images;
using Photobooth.Web.Infrastructure.LiveView;

namespace Photobooth.Web.Api;

[ApiController]
[Route("api")]
public class PhotoboothController : ControllerBase
{
    private readonly ICameraService _camera;
    private readonly ILiveViewService _liveView;
    private readonly IImageService _imageService;
    private readonly IGalleryService _galleryService;
    private readonly IPrintService _printService;
    private readonly IPrintQueueService _printQueueService;
    private readonly IQrCodeService _qrCodeService;
    private readonly IBackgroundSelectionStore _selectionStore;
    private readonly BackgroundsAvailability _availability;
    private readonly PhotoboothOptions _options;
    private readonly ILogger<PhotoboothController> _logger;

    public PhotoboothController(
        ICameraService camera,
        ILiveViewService liveView,
        IImageService imageService,
        IGalleryService galleryService,
        IPrintService printService,
        IPrintQueueService printQueueService,
        IQrCodeService qrCodeService,
        IBackgroundSelectionStore selectionStore,
        BackgroundsAvailability availability,
        IOptions<PhotoboothOptions> options,
        ILogger<PhotoboothController> logger)
    {
        _camera = camera;
        _liveView = liveView;
        _imageService = imageService;
        _galleryService = galleryService;
        _printService = printService;
        _printQueueService = printQueueService;
        _qrCodeService = qrCodeService;
        _selectionStore = selectionStore;
        _availability = availability;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// Get client configuration.
    /// </summary>
    [HttpGet("config")]
    public ActionResult<ClientConfig> GetConfig()
    {
        return new ClientConfig
        {
            EventTitle = _options.EventTitle,
            EventSubtitle = _options.EventSubtitle,
            CountdownSeconds = _options.CountdownSeconds,
            EnablePrint = _options.EnablePrint,
            EnableQr = _options.EnableQr,
            EnableDelete = _options.EnableDelete,
            EnableLiveView = _options.EnableLiveView,
            AutoResetTimeoutSeconds = _options.AutoResetTimeoutSeconds,
            Language = _options.Language,
            EnableBackgrounds = _options.EnableBackgrounds && _availability.Enabled,
            HarmonizationDefaults = _options.Harmonization.ToSettings()
        };
    }

    /// <summary>
    /// Capture a photo.
    /// </summary>
    [HttpPost("capture")]
    public async Task<ActionResult<CaptureResponse>> Capture(CancellationToken ct)
    {
        _logger.LogInformation("API: Capture requested");

        try
        {
            // Pause live view for capture
            await _liveView.PauseAsync(ct);

            try
            {
                // Perform capture
                var result = await _camera.CaptureAsync(ct);

                if (!result.Success)
                {
                    _logger.LogError("API: Capture failed: {Error}", result.ErrorMessage);
                    return Ok(CaptureResponse.Failure(result.ErrorMessage ?? "Capture failed"));
                }

                // Process image (move files, generate thumbnail)
                var metadata = await _imageService.ProcessCapturedImageAsync(
                    result.JpegPath!,
                    result.RawPath);

                _logger.LogInformation("API: Capture successful: {FileName}", metadata.FileName);

                var imageUrl = $"/api/images/{metadata.FileName}";
                return Ok(CaptureResponse.Ok(metadata.FileName, imageUrl));
            }
            finally
            {
                // Always resume live view
                await _liveView.ResumeAsync(ct);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "API: Capture failed with exception");
            return Ok(CaptureResponse.Failure("Capture failed. Please try again."));
        }
    }

    /// <summary>
    /// Get gallery images.
    /// </summary>
    [HttpGet("gallery")]
    public async Task<ActionResult<GalleryResponse>> GetGallery()
    {
        var images = await _galleryService.GetAllImagesAsync();

        var imageInfos = images.Select(img =>
        {
            var effective = ImageVariants.EffectiveFileName(img.FileName, _options.ImagesDirectory);
            var hasBg = effective != img.FileName;
            return new ImageInfo
            {
                FileName = img.FileName,
                CapturedAt = img.CapturedAt,
                ImageUrl = $"/api/images/{effective}",
                ThumbnailUrl = $"/api/thumbs/{effective}",
                DisplayUrl = $"/api/display/{effective}",
                HasBackground = hasBg,
                AppliedBackgroundId = hasBg ? _selectionStore.Read(img.FileName) : null,
                Harmonization = hasBg ? _selectionStore.ReadSettings(img.FileName) : null
            };
        }).ToList();

        return new GalleryResponse { Images = imageInfos };
    }

    /// <summary>
    /// Print an image.
    /// </summary>
    [HttpPost("print/{fileName}")]
    public async Task<ActionResult<PrintResponse>> Print(string fileName)
    {
        _logger.LogInformation("API: Print requested for {FileName}", fileName);

        var result = await _printService.PrintAsync(fileName);

        if (result.Success)
        {
            return Ok(PrintResponse.Ok());
        }

        return Ok(PrintResponse.Failure(result.ErrorMessage ?? "Print failed"));
    }

    /// <summary>
    /// Delete an image (soft delete - moves to deleted folder).
    /// </summary>
    [HttpDelete("images/{fileName}")]
    public async Task<ActionResult> DeleteImage(string fileName)
    {
        _logger.LogInformation("API: Delete requested for {FileName}", fileName);

        // Validate filename
        var sanitizedName = Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(sanitizedName) || sanitizedName != fileName)
        {
            return BadRequest("Invalid filename");
        }

        try
        {
            await _imageService.DeleteImageAsync(fileName);
            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete image {FileName}", fileName);
            return StatusCode(500, "Failed to delete image");
        }
    }

    /// <summary>
    /// Cancel a print job.
    /// </summary>
    [HttpDelete("print/queue/{trackingId}")]
    public async Task<ActionResult> CancelPrint(string trackingId)
    {
        _logger.LogInformation("API: Cancel print requested for {TrackingId}", trackingId);

        var success = await _printQueueService.CancelJobAsync(trackingId);

        if (success)
        {
            return Ok();
        }

        return NotFound();
    }

    /// <summary>
    /// Get QR code for an image.
    /// </summary>
    [HttpGet("qrcode/{fileName?}")]
    public ActionResult GetQrCode(string? fileName = null)
    {
        var effective = string.IsNullOrEmpty(fileName)
            ? fileName
            : ImageVariants.EffectiveFileName(fileName, _options.ImagesDirectory);
        var dataUrl = _qrCodeService.GenerateQrCodeDataUrl(effective);

        if (string.IsNullOrEmpty(dataUrl))
        {
            return NotFound();
        }

        // Return just the data URL string
        return Ok(new { dataUrl });
    }

    /// <summary>
    /// Check if live view is streaming.
    /// </summary>
    [HttpGet("liveview/status")]
    public ActionResult GetLiveViewStatus()
    {
        return Ok(new
        {
            isStreaming = _liveView.IsStreaming,
            isPaused = _liveView.IsPaused
        });
    }
}
