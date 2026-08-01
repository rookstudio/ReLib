namespace ReLib.Engine.Abstractions.Process;

/// <summary>Platform-agnostic runner for external (non-Java) shell commands.
/// Implementations handle OS detection internally so callers stay cross-platform.
/// Used for pre-launch and post-exit commands.</summary>
public interface IShellCommandRunner
{
    /// <summary>Run a command via the system shell and wait for exit.
    /// On Linux/macOS: /bin/sh -c "{command}".
    /// On Windows: cmd.exe /c "{command}".</summary>
    Task<ProcessResult> RunAsync(
        string command,
        string workingDirectory,
        CancellationToken ct = default);
}
