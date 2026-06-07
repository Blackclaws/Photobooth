using System.Net.Http.Json;
using Photobooth.Shared;

namespace Photobooth.Client.Services;

/// <summary>
/// HTTP client for the Photobooth API.
/// </summary>
public sealed class PhotoboothApiClient
{
    private readonly HttpClient _http;

    public PhotoboothApiClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<ClientConfig?> GetConfigAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<ClientConfig>("api/config");
        }
        catch
        {
            return null;
        }
    }

    public async Task<CaptureResponse> CaptureAsync(CancellationToken ct = default)
    {
        try
        {
            var response = await _http.PostAsync("api/capture", null, ct);
            var result = await response.Content.ReadFromJsonAsync<CaptureResponse>(ct);
            return result ?? CaptureResponse.Failure("Invalid response from server");
        }
        catch (HttpRequestException ex)
        {
            return CaptureResponse.Failure($"Network error: {ex.Message}");
        }
        catch (TaskCanceledException)
        {
            return CaptureResponse.Failure("Request timed out");
        }
        catch (Exception ex)
        {
            return CaptureResponse.Failure($"Error: {ex.Message}");
        }
    }

    public async Task<GalleryResponse?> GetGalleryAsync()
    {
        try
        {
            return await _http.GetFromJsonAsync<GalleryResponse>("api/gallery");
        }
        catch
        {
            return null;
        }
    }

    public async Task<PrintResponse> PrintAsync(string fileName)
    {
        try
        {
            var response = await _http.PostAsync($"api/print/{Uri.EscapeDataString(fileName)}", null);
            var result = await response.Content.ReadFromJsonAsync<PrintResponse>();
            return result ?? PrintResponse.Failure("Invalid response from server");
        }
        catch (Exception ex)
        {
            return PrintResponse.Failure($"Error: {ex.Message}");
        }
    }

    public async Task<bool> DeleteImageAsync(string fileName)
    {
        try
        {
            var response = await _http.DeleteAsync($"api/images/{Uri.EscapeDataString(fileName)}");
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> CancelPrintAsync(string trackingId)
    {
        try
        {
            var response = await _http.DeleteAsync($"api/print/queue/{Uri.EscapeDataString(trackingId)}");
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<string?> GetQrCodeDataUrlAsync(string? fileName = null)
    {
        try
        {
            var url = string.IsNullOrEmpty(fileName)
                ? "api/qrcode"
                : $"api/qrcode/{Uri.EscapeDataString(fileName)}";

            var response = await _http.GetFromJsonAsync<QrCodeResponse>(url);
            return response?.DataUrl;
        }
        catch
        {
            return null;
        }
    }

    private sealed record QrCodeResponse(string DataUrl);
}
