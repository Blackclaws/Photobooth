using System.Security.Cryptography;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Infrastructure.Matting;

/// <summary>
/// Ensures a model .onnx file is present and (when pinned) integrity-checked.
/// Downloads on first run; returns null on any failure so callers can disable matting.
/// </summary>
public sealed class ModelProvisioner
{
    private readonly HttpClient _http;
    private readonly ILogger<ModelProvisioner> _logger;

    public ModelProvisioner(HttpClient http, ILogger<ModelProvisioner> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<string?> EnsureModelAsync(MatteModelDescriptor d, string modelsDirectory, CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(modelsDirectory);
            var path = Path.Combine(modelsDirectory, d.ModelFileName);

            if (File.Exists(path))
            {
                if (string.IsNullOrEmpty(d.Sha256) || await HashMatchesAsync(path, d.Sha256, ct))
                    return path;
                _logger.LogWarning("Model {File} present but SHA-256 mismatch; re-downloading.", d.ModelFileName);
            }

            _logger.LogInformation("Downloading model {File} from {Url}", d.ModelFileName, d.DownloadUrl);
            var bytes = await _http.GetByteArrayAsync(d.DownloadUrl, ct);

            if (!string.IsNullOrEmpty(d.Sha256))
            {
                var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                if (!string.Equals(actual, d.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogError("Model {File} SHA-256 mismatch (expected {Exp}, got {Act}).", d.ModelFileName, d.Sha256, actual);
                    return null;
                }
            }

            await File.WriteAllBytesAsync(path, bytes, ct);
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Model provisioning failed for {File}", d.ModelFileName);
            return null;
        }
    }

    private static async Task<bool> HashMatchesAsync(string path, string expected, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        return string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase);
    }
}
