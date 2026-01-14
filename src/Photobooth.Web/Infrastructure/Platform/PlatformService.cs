using System.Diagnostics;

namespace Photobooth.Web.Infrastructure.Platform;

/// <summary>
/// Platform service implementation for OS detection and command execution.
/// </summary>
public sealed class PlatformService : IPlatformService
{
    private readonly ILogger<PlatformService> _logger;

    public PlatformService(ILogger<PlatformService> logger)
    {
        _logger = logger;
    }

    public bool IsWindows => OperatingSystem.IsWindows();
    public bool IsLinux => OperatingSystem.IsLinux();

    public Task<CommandResult> ExecuteCommandAsync(
        string command,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        return ExecuteCommandAsync(command, TimeSpan.FromMinutes(2), workingDirectory, ct);
    }

    public async Task<CommandResult> ExecuteCommandAsync(
        string command,
        TimeSpan timeout,
        string? workingDirectory = null,
        CancellationToken ct = default)
    {
        _logger.LogDebug("Executing command: {Command}", command);

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = IsWindows ? "cmd.exe" : "/bin/bash",
                Arguments = IsWindows ? $"/c {command}" : $"-c \"{command}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = workingDirectory ?? Directory.GetCurrentDirectory()
            };

            using var process = new Process { StartInfo = startInfo };
            process.Start();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);

            var outputTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var errorTask = process.StandardError.ReadToEndAsync(cts.Token);

            await process.WaitForExitAsync(cts.Token);

            var output = await outputTask;
            var error = await errorTask;

            _logger.LogDebug("Command exit code: {ExitCode}", process.ExitCode);

            return new CommandResult
            {
                Success = process.ExitCode == 0,
                Output = output,
                Error = error,
                ExitCode = process.ExitCode
            };
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Command timed out: {Command}", command);
            return CommandResult.Failure("Command timed out");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to execute command: {Command}", command);
            return CommandResult.Failure(ex.Message);
        }
    }
}
