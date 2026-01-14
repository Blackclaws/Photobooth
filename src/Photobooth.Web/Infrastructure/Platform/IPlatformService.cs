namespace Photobooth.Web.Infrastructure.Platform;

/// <summary>
/// Platform abstraction for OS detection and command execution.
/// </summary>
public interface IPlatformService
{
    /// <summary>
    /// Returns true if running on Windows.
    /// </summary>
    bool IsWindows { get; }

    /// <summary>
    /// Returns true if running on Linux.
    /// </summary>
    bool IsLinux { get; }

    /// <summary>
    /// Executes a shell command and returns the result.
    /// </summary>
    Task<CommandResult> ExecuteCommandAsync(
        string command,
        string? workingDirectory = null,
        CancellationToken ct = default);

    /// <summary>
    /// Executes a shell command with timeout.
    /// </summary>
    Task<CommandResult> ExecuteCommandAsync(
        string command,
        TimeSpan timeout,
        string? workingDirectory = null,
        CancellationToken ct = default);
}

/// <summary>
/// Result of a shell command execution.
/// </summary>
public sealed record CommandResult
{
    public required bool Success { get; init; }
    public string Output { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
    public int ExitCode { get; init; }

    public static CommandResult Failure(string error, int exitCode = -1) =>
        new() { Success = false, Error = error, ExitCode = exitCode };

    public static CommandResult Ok(string output, int exitCode = 0) =>
        new() { Success = true, Output = output, ExitCode = exitCode };
}
