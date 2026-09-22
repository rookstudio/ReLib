using System.Diagnostics;
using Microsoft.Extensions.Logging;

using ReLib.Engine.Abstractions.Process;
namespace ReLib.Engine.Process.Shell;

/// <summary>Cross-platform shell command runner. Detects the OS at runtime and selects the
/// appropriate shell — <c>/bin/sh -c</c> on Linux/macOS, <c>cmd.exe /c</c> on Windows.</summary>
internal sealed class SystemShellRunner : IShellCommandRunner
{
    private readonly ILogger? _logger;

    /// <param name="logger">Optional logger.</param>
    public SystemShellRunner(ILogger<SystemShellRunner>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>Run a shell command in the given working directory, capturing output.</summary>
    public async Task<ProcessResult> RunAsync(
        string command, string workingDirectory, CancellationToken ct = default)
    {
        var startTime = DateTime.UtcNow;

        var (fileName, arguments) = OperatingSystem.IsWindows()
            ? ("cmd.exe", $"/c \"{command}\"")
            : ("/bin/sh", $"-c \"{command.Replace("\"", "\\\"", StringComparison.Ordinal)}\"");

        _logger?.LogInformation("Running shell command: {FileName} {Arguments} in {WorkingDir}",
            fileName, arguments, workingDirectory);

        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var process = System.Diagnostics.Process.Start(psi);
        if (process == null)
        {
            _logger?.LogError("Shell command failed to start: {FileName} {Arguments}", fileName, arguments);
            return new ProcessResult
            {
                ExitCode = -1,
                ErrorMessage = $"Shell command failed to start: {fileName} {arguments}",
                Duration = DateTime.UtcNow - startTime,
            };
        }

        // Register cancellation to kill the child process
        using var cancelKill = ct.Register(() =>
        {
            try { process.Kill(); } catch { /* process may already have exited */ }
        });

        // Read stdout and stderr concurrently to avoid deadlock.
        // Do NOT pass ct here — after Kill() closes the pipes, reads complete via EOF naturally.
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // process.Kill() already called by the cancellation registration
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        var duration = DateTime.UtcNow - startTime;

        _logger?.LogInformation("Shell command exited: exitCode={ExitCode} duration={Duration:F1}s",
            process.ExitCode, duration.TotalSeconds);

        if (process.ExitCode != 0)
        {
            var truncated = stderr?.Length > 500 ? stderr[..500] + "..." : stderr;
            _logger?.LogWarning("Shell command non-zero exit: {ExitCode}. stderr={Stderr}",
                process.ExitCode, truncated);
        }

        return new ProcessResult
        {
            ExitCode = process.ExitCode,
            Stdout = stdout,
            Stderr = stderr,
            Duration = duration,
            ErrorMessage = process.ExitCode != 0
                ? $"Shell command exited with code {process.ExitCode}: {stderr?.Trim()}"
                : null,
        };
    }
}
