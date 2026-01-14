using System.Diagnostics;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;
using Photobooth.Web.Infrastructure.Platform;

namespace Photobooth.Web.Infrastructure.Camera;

/// <summary>
/// Camera service implementation using gphoto2 for Linux.
/// Only handles capture - live view is managed by MjpegLiveViewService.
/// </summary>
public sealed class GPhoto2CameraService : ICameraService
{
    private readonly CameraOptions _options;
    private readonly IPlatformService _platform;
    private readonly ILogger<GPhoto2CameraService> _logger;
    private readonly SemaphoreSlim _captureLock = new(1, 1);

    public GPhoto2CameraService(
        IOptions<CameraOptions> options,
        IPlatformService platform,
        ILogger<GPhoto2CameraService> logger)
    {
        _options = options.Value;
        _platform = platform;
        _logger = logger;
    }

    public bool SupportsLiveView => true;

    public async Task<CaptureResult> CaptureAsync(CancellationToken ct = default)
    {
        await _captureLock.WaitAsync(ct);
        try
        {
            var maxAttempts = _options.CaptureRetryCount + 1;
            CaptureResult? lastResult = null;

            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                if (attempt > 1)
                {
                    _logger.LogInformation("Retry attempt {Attempt}/{Max}...", attempt, maxAttempts);
                    await Task.Delay(_options.CaptureRetryDelayMs, ct);
                }

                lastResult = await TryCaptureAsync(attempt, ct);

                if (lastResult.Success)
                {
                    return lastResult;
                }

                // If it's a PTP session error, wait a bit longer before retry
                if (lastResult.ErrorMessage?.Contains("PTP") == true)
                {
                    _logger.LogWarning("PTP session error, waiting before retry...");
                    await Task.Delay(500, ct);
                }
            }

            return lastResult ?? CaptureResult.Failure("Capture failed after all retries");
        }
        finally
        {
            _captureLock.Release();
        }
    }

    private async Task<CaptureResult> TryCaptureAsync(int attempt, CancellationToken ct)
    {
        _logger.LogInformation("Starting capture (attempt {Attempt})...", attempt);

        var timeout = TimeSpan.FromSeconds(_options.CaptureTimeoutSeconds);
        var result = await _platform.ExecuteCommandAsync(
            _options.CaptureCommand,
            timeout,
            ct: ct);

        _logger.LogDebug("Capture command output: {Output}", result.Output);

        if (!result.Success || !result.Output.Contains(_options.SuccessMessage))
        {
            var error = string.IsNullOrEmpty(result.Error)
                ? result.Output.Contains("error", StringComparison.OrdinalIgnoreCase)
                    ? result.Output
                    : "Capture failed - success message not found"
                : result.Error;
            _logger.LogWarning("Capture attempt {Attempt} failed: {Error}", attempt, error);
            return CaptureResult.Failure(error);
        }

        // Find the downloaded files
        var jpegPath = FindCapturedFile(_options.JpgFilename);
        var rawPath = FindCapturedFile(_options.RawFilename);

        if (string.IsNullOrEmpty(jpegPath))
        {
            _logger.LogWarning("JPEG file not found after capture attempt {Attempt}", attempt);
            return CaptureResult.Failure("JPEG file not found after capture");
        }

        _logger.LogInformation("Capture successful: JPEG={Jpeg}, RAW={Raw}", jpegPath, rawPath);
        return CaptureResult.Ok(jpegPath, rawPath);
    }

    private string? FindCapturedFile(string filename)
    {
        // Look in current directory (where gphoto2 downloads to)
        var path = Path.Combine(Directory.GetCurrentDirectory(), filename);
        if (File.Exists(path))
        {
            return path;
        }

        // Also check working directory patterns
        var patterns = new[] { filename, $"*.{Path.GetExtension(filename).TrimStart('.')}" };
        foreach (var pattern in patterns)
        {
            var files = Directory.GetFiles(Directory.GetCurrentDirectory(), pattern)
                .OrderByDescending(File.GetCreationTime)
                .FirstOrDefault();
            if (files != null)
            {
                return files;
            }
        }

        return null;
    }
}
