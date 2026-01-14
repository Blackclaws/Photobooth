using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Infrastructure.LiveView;

/// <summary>
/// Live view hosted service that streams MJPEG frames from gphoto2.
/// Automatically starts with the application and runs continuously.
/// </summary>
public sealed class MjpegLiveViewService : ILiveViewService, IHostedService, IAsyncDisposable
{
    private readonly CameraOptions _options;
    private readonly PhotoboothOptions _photoboothOptions;
    private readonly ILogger<MjpegLiveViewService> _logger;
    private Process? _captureProcess;
    private CancellationTokenSource? _streamCts;
    private readonly Channel<byte[]> _frameChannel;
    private Task? _readTask;
    private Task? _reconnectTask;
    private int _frameCount;
    private bool _isPaused;
    private readonly SemaphoreSlim _pauseLock = new(1, 1);

    // JPEG markers
    private const byte MarkerPrefix = 0xFF;
    private const byte SOI = 0xD8;  // Start of Image
    private const byte EOI = 0xD9;  // End of Image

    public MjpegLiveViewService(
        IOptions<CameraOptions> options,
        IOptions<PhotoboothOptions> photoboothOptions,
        ILogger<MjpegLiveViewService> logger)
    {
        _options = options.Value;
        _photoboothOptions = photoboothOptions.Value;
        _logger = logger;

        // Bounded channel with drop-oldest to prevent memory buildup
        _frameChannel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(5)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = false,
            SingleWriter = true
        });
    }

    public bool IsStreaming => _captureProcess is { HasExited: false };
    public bool IsPaused => _isPaused;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_photoboothOptions.EnableLiveView)
        {
            _logger.LogInformation("Live view is disabled in configuration");
            return;
        }

        _logger.LogInformation("Live view hosted service starting...");
        _streamCts = new CancellationTokenSource();

        // Start the reconnect loop that keeps live view running
        _reconnectTask = RunReconnectLoopAsync(_streamCts.Token);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Live view hosted service stopping...");

        _streamCts?.Cancel();

        if (_reconnectTask is not null)
        {
            try
            {
                await _reconnectTask.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }
            catch (OperationCanceledException) { }
            catch (TimeoutException)
            {
                _logger.LogWarning("Reconnect task did not stop in time");
            }
        }

        await StopCaptureProcessAsync(cancellationToken);
        _streamCts?.Dispose();

        _logger.LogInformation("Live view hosted service stopped");
    }

    public async Task PauseAsync(CancellationToken ct = default)
    {
        await _pauseLock.WaitAsync(ct);
        try
        {
            if (_isPaused) return;

            _logger.LogInformation("Pausing live view for capture...");
            _isPaused = true;
            await StopCaptureProcessAsync(ct);
            _logger.LogInformation("Live view paused");
        }
        finally
        {
            _pauseLock.Release();
        }
    }

    public async Task ResumeAsync(CancellationToken ct = default)
    {
        await _pauseLock.WaitAsync(ct);
        try
        {
            if (!_isPaused) return;

            _logger.LogInformation("Resuming live view...");
            _isPaused = false;
            // The reconnect loop will restart the process
            _logger.LogInformation("Live view resumed");
        }
        finally
        {
            _pauseLock.Release();
        }
    }

    private async Task RunReconnectLoopAsync(CancellationToken ct)
    {
        _logger.LogDebug("Starting live view reconnect loop");

        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Don't try to start if paused
                if (_isPaused)
                {
                    await Task.Delay(500, ct);
                    continue;
                }

                // Start if not running
                if (!IsStreaming)
                {
                    _logger.LogInformation("Starting live view capture process...");
                    await StartCaptureProcessAsync(ct);
                }

                // Wait before checking again
                await Task.Delay(2000, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error in live view reconnect loop, retrying...");
                await Task.Delay(3000, ct);
            }
        }

        _logger.LogDebug("Live view reconnect loop ended");
    }

    private async Task StartCaptureProcessAsync(CancellationToken ct)
    {
        if (IsStreaming) return;

        _frameCount = 0;

        try
        {
            _captureProcess = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "/bin/bash",
                    Arguments = $"-c \"{_options.LiveViewCommand}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                },
                EnableRaisingEvents = true
            };

            _captureProcess.ErrorDataReceived += (sender, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    _logger.LogDebug("gphoto2 stderr: {Data}", e.Data);
                }
            };

            _captureProcess.Start();
            _captureProcess.BeginErrorReadLine();

            _logger.LogInformation("Live view process started (PID: {Pid})", _captureProcess.Id);

            // Start reading frames in background
            _readTask = ReadFramesAsync(_captureProcess.StandardOutput.BaseStream, _streamCts?.Token ?? ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start live view capture process");
            throw;
        }
    }

    private async Task StopCaptureProcessAsync(CancellationToken ct)
    {
        if (_captureProcess is null) return;

        var pid = 0;
        try
        {
            if (!_captureProcess.HasExited)
                pid = _captureProcess.Id;
        }
        catch { }

        if (!_captureProcess.HasExited)
        {
            try
            {
                _logger.LogDebug("Stopping live view process (PID: {Pid})...", pid);
                _captureProcess.Kill(entireProcessTree: true);

                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                waitCts.CancelAfter(TimeSpan.FromSeconds(3));

                try
                {
                    await _captureProcess.WaitForExitAsync(waitCts.Token);
                    _logger.LogDebug("Live view process exited with code {ExitCode}", _captureProcess.ExitCode);
                }
                catch (OperationCanceledException)
                {
                    _logger.LogWarning("Live view process did not exit in time");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error stopping capture process");
            }
        }

        _captureProcess.Dispose();
        _captureProcess = null;

        // Wait for USB device to be fully released
        _logger.LogDebug("Waiting {Delay}ms for camera USB release...", _options.LiveViewStopDelayMs);
        await Task.Delay(_options.LiveViewStopDelayMs, ct);

        _logger.LogInformation("Live view process stopped (frames captured: {Count})", _frameCount);
    }

    public async IAsyncEnumerable<byte[]> GetFramesAsync(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var frame in _frameChannel.Reader.ReadAllAsync(ct))
        {
            yield return frame;
        }
    }

    private async Task ReadFramesAsync(Stream stream, CancellationToken ct)
    {
        _logger.LogDebug("Starting frame reader");

        var readBuffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var frameBuffer = new MemoryStream(256 * 1024);
        var inFrame = false;
        var lastByte = (byte)0;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                int bytesRead;
                try
                {
                    bytesRead = await stream.ReadAsync(readBuffer.AsMemory(), ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (bytesRead == 0)
                {
                    _logger.LogWarning("Live view stream ended unexpectedly");
                    break;
                }

                // Process the buffer looking for JPEG frame boundaries
                for (var i = 0; i < bytesRead; i++)
                {
                    var currentByte = readBuffer[i];

                    if (lastByte == MarkerPrefix && currentByte == SOI)
                    {
                        frameBuffer.SetLength(0);
                        frameBuffer.WriteByte(MarkerPrefix);
                        frameBuffer.WriteByte(SOI);
                        inFrame = true;
                    }
                    else if (lastByte == MarkerPrefix && currentByte == EOI && inFrame)
                    {
                        frameBuffer.WriteByte(EOI);

                        var frameData = frameBuffer.ToArray();
                        _frameCount++;

                        if (!_frameChannel.Writer.TryWrite(frameData))
                        {
                            _logger.LogDebug("Frame dropped (channel full)");
                        }

                        inFrame = false;
                        frameBuffer.SetLength(0);
                    }
                    else if (inFrame)
                    {
                        frameBuffer.WriteByte(currentByte);
                    }

                    lastByte = currentByte;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Error reading MJPEG frames");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(readBuffer);
            _logger.LogDebug("Frame reader stopped (total frames: {Count})", _frameCount);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None);
        _pauseLock.Dispose();
    }
}
