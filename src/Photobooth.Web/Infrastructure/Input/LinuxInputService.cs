using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Options;
using Photobooth.Web.Configuration;

namespace Photobooth.Web.Infrastructure.Input;

/// <summary>
/// Background service that monitors a Linux input device for footpedal key presses.
/// Reads from /dev/input/event* devices using the Linux evdev interface.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxInputService : BackgroundService, IFootpedalService
{
    private readonly IOptionsMonitor<FootpedalOptions> _options;
    private readonly ILogger<LinuxInputService> _logger;
    private readonly TimeSpan _reconnectDelay = TimeSpan.FromSeconds(5);

    private DateTimeOffset _lastTrigger = DateTimeOffset.MinValue;
    private volatile bool _isConnected;

    // Linux input event constants
    private const ushort EV_KEY = 0x01;
    private const int KEY_PRESSED = 1;

    // Linux input_event struct size on 64-bit systems
    // struct input_event { struct timeval time; __u16 type; __u16 code; __s32 value; }
    // timeval on 64-bit: 8 bytes (tv_sec) + 8 bytes (tv_usec) = 16 bytes
    // Total: 16 + 2 + 2 + 4 = 24 bytes
    private const int InputEventSize = 24;

    public event EventHandler? CaptureTriggered;

    public bool IsConnected => _isConnected;

    public LinuxInputService(
        IOptionsMonitor<FootpedalOptions> options,
        ILogger<LinuxInputService> logger)
    {
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opts = _options.CurrentValue;

        if (!opts.Enabled)
        {
            _logger.LogInformation("Footpedal support is disabled");
            return;
        }

        if (string.IsNullOrWhiteSpace(opts.InputDevicePath))
        {
            _logger.LogWarning("Footpedal enabled but no InputDevicePath configured");
            return;
        }

        _logger.LogInformation(
            "Footpedal monitor starting - Device: {Device}, Debounce: {Debounce}ms",
            opts.InputDevicePath, opts.DebounceMs);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await MonitorDeviceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (FileNotFoundException)
            {
                _logger.LogWarning(
                    "Footpedal device not found: {Device}. Retrying in {Delay}s...",
                    opts.InputDevicePath, _reconnectDelay.TotalSeconds);
            }
            catch (UnauthorizedAccessException)
            {
                _logger.LogError(
                    "Permission denied reading {Device}. Add user to 'input' group: sudo usermod -aG input $USER",
                    opts.InputDevicePath);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error monitoring footpedal device");
            }

            _isConnected = false;

            if (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(_reconnectDelay, stoppingToken);
            }
        }

        _logger.LogInformation("Footpedal monitor stopped");
    }

    private async Task MonitorDeviceAsync(CancellationToken ct)
    {
        var devicePath = _options.CurrentValue.InputDevicePath!;

        await using var stream = new FileStream(
            devicePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite,
            bufferSize: InputEventSize,
            useAsync: true);

        // Close stream when cancellation requested to unblock ReadAsync
        await using var registration = ct.Register(() => stream.Close());

        _isConnected = true;
        _logger.LogInformation("Connected to footpedal device: {Device}", devicePath);

        var buffer = new byte[InputEventSize];

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var bytesRead = await stream.ReadAsync(buffer, ct);

                if (bytesRead == 0)
                {
                    _logger.LogWarning("Footpedal device disconnected (EOF)");
                    break;
                }

                if (bytesRead == InputEventSize)
                {
                    ProcessInputEvent(buffer);
                }
            }
        }
        catch (ObjectDisposedException) when (ct.IsCancellationRequested)
        {
            // Expected when stream is closed due to cancellation
        }
        catch (IOException) when (ct.IsCancellationRequested)
        {
            // Expected when stream is closed due to cancellation
        }
    }

    private void ProcessInputEvent(ReadOnlySpan<byte> buffer)
    {
        // Parse the input_event struct
        // Offset 0-15: timeval (ignored)
        // Offset 16-17: type (ushort)
        // Offset 18-19: code (ushort, for logging only)
        // Offset 20-23: value (int)

        var type = MemoryMarshal.Read<ushort>(buffer.Slice(16, 2));
        var code = MemoryMarshal.Read<ushort>(buffer.Slice(18, 2));
        var value = MemoryMarshal.Read<int>(buffer.Slice(20, 4));

        // Only process key press events (not release or repeat)
        // Accept any key since the footpedal is a dedicated single-button device
        if (type != EV_KEY || value != KEY_PRESSED)
            return;

        // Apply debouncing
        var opts = _options.CurrentValue;
        var now = DateTimeOffset.UtcNow;
        if ((now - _lastTrigger).TotalMilliseconds < opts.DebounceMs)
        {
            _logger.LogDebug("Footpedal press debounced (within {Ms}ms window)", opts.DebounceMs);
            return;
        }

        _lastTrigger = now;
        _logger.LogInformation("Footpedal capture triggered (keycode: {Code})", code);

        CaptureTriggered?.Invoke(this, EventArgs.Empty);
    }
}
