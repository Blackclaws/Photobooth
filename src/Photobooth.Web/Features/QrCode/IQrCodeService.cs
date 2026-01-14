namespace Photobooth.Web.Features.QrCode;

/// <summary>
/// Service for generating QR codes.
/// </summary>
public interface IQrCodeService
{
    /// <summary>
    /// Generates a QR code image as a base64 data URL.
    /// </summary>
    /// <param name="imageFileName">Optional image filename to include in the URL.</param>
    /// <returns>Data URL containing the QR code PNG image.</returns>
    string GenerateQrCodeDataUrl(string? imageFileName = null);

    /// <summary>
    /// Gets the share URL for an image.
    /// </summary>
    /// <param name="imageFileName">Optional image filename.</param>
    /// <returns>The full share URL.</returns>
    string GetShareUrl(string? imageFileName = null);
}
