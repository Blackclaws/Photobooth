using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using QRCoder;

namespace Photobooth.Web.Features.QrCode;

/// <summary>
/// Service for generating QR codes using QRCoder library.
/// </summary>
public sealed class QrCodeService : IQrCodeService
{
    private readonly CloudShareOptions _options;
    private readonly ILogger<QrCodeService> _logger;

    public QrCodeService(
        IOptions<CloudShareOptions> options,
        ILogger<QrCodeService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public string GenerateQrCodeDataUrl(string? imageFileName = null)
    {
        var url = GetShareUrl(imageFileName);

        _logger.LogDebug("Generating QR code for URL: {Url}", url);

        using var qrGenerator = new QRCodeGenerator();
        var qrCodeData = qrGenerator.CreateQrCode(url, QRCodeGenerator.ECCLevel.H);

        using var qrCode = new PngByteQRCode(qrCodeData);
        var pngBytes = qrCode.GetGraphic(10);

        var dataUrl = $"data:image/png;base64,{Convert.ToBase64String(pngBytes)}";

        _logger.LogDebug("Generated QR code data URL ({Length} bytes)", dataUrl.Length);

        return dataUrl;
    }

    public string GetShareUrl(string? imageFileName = null)
    {
        if (string.IsNullOrEmpty(imageFileName))
        {
            return _options.ShareUrl;
        }

        // Generate Nextcloud WebDAV direct file URL
        // Input ShareUrl format: https://cloud.example.com/s/{shareToken}
        // Output format: https://cloud.example.com/public.php/dav/files/{shareToken}/{filename}
        var shareUrl = _options.ShareUrl.TrimEnd('/');
        var shareIndex = shareUrl.LastIndexOf("/s/", StringComparison.OrdinalIgnoreCase);

        if (shareIndex < 0)
        {
            _logger.LogWarning("ShareUrl does not contain '/s/' pattern, returning as-is: {ShareUrl}", shareUrl);
            return shareUrl;
        }

        var baseUrl = shareUrl[..shareIndex];
        var shareToken = shareUrl[(shareIndex + 3)..]; // Skip "/s/"

        return $"{baseUrl}/public.php/dav/files/{shareToken}/{Uri.EscapeDataString(imageFileName)}";
    }
}
