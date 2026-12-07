namespace ReLib.Engine.Abstractions.Process;

/// <summary>Configuration for launching a Java process.</summary>
public sealed record ProcessLaunchConfig
{
    /// <summary>Path to the Java executable.</summary>
    public required string JavaPath { get; init; }

    /// <summary>Main class to execute.</summary>
    public required string MainClass { get; init; }

    // Agents are NOT a separate property: they are carried in JvmArguments with the correct
    // -javaagent: prefix, added by ArgumentMerger during profile merging. Keeping a second
    // path for raw agent strings would double-emit them (arg merger + process launcher).

    /// <summary>JVM arguments (each element is one argument token).</summary>
    public required IReadOnlyList<string> JvmArguments { get; init; }

    /// <summary>Game arguments (each element is one argument token).</summary>
    public required IReadOnlyList<string> GameArguments { get; init; }

    /// <summary>Working directory for the child process.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>Extra environment variables for the child process.</summary>
    public IReadOnlyDictionary<string, string>? EnvironmentVariables { get; init; }

    /// <summary>Key-value pairs of strings to censor from process output and command-line
    /// previews. Key → replacement. The built-in process launcher applies it to stdout/stderr,
    /// live output lines and its <c>BuildCommandLine</c> result, so a token embedded in an
    /// argument cannot reach a debug log or a printed preview.</summary>
    public IReadOnlyDictionary<string, string>? CensorFilter { get; init; }

    /// <summary>Optional sink for stdout/stderr lines while the process is still running.
    /// Each report carries one line without its newline; stdout and stderr arrive on separate
    /// reader loops, so callers must treat the sink as thread-safe. The same line is still
    /// retained in <see cref="ProcessResult.Stdout"/>/<see cref="ProcessResult.Stderr"/> when
    /// <see cref="CaptureOutput"/> is enabled. Ignored for detached launches (no pipes are
    /// created) and for a launcher implementation that does not stream output.</summary>
    public IProgress<ProcessOutputLine>? OutputProgress { get; init; }

    /// <summary>Whether the waited launch retains stdout/stderr in the returned
    /// <see cref="ProcessResult"/>. Default <see langword="true"/>. Set it to
    /// <see langword="false"/> for a long-running game whose console is consumed through
    /// <see cref="OutputProgress"/> only: the pipes are still drained, but the text is not
    /// accumulated in memory for the whole session.</summary>
    public bool CaptureOutput { get; init; } = true;

    /// <summary>Censor every occurrence of the keys in this configuration from
    /// <paramref name="text"/>, using the paired replacement. A null/empty
    /// <see cref="CensorFilter"/> returns <paramref name="text"/> unchanged; empty keys are
    /// ignored because a zero-length pattern is invalid in a string replace.</summary>
    public string Censor(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (CensorFilter is not { Count: > 0 })
            return text;

        var result = text;
        foreach (var (pattern, replacement) in CensorFilter)
        {
            if (string.IsNullOrEmpty(pattern))
                continue;
            result = result.Replace(pattern, replacement, StringComparison.Ordinal);
        }
        return result;
    }
}

/// <summary>One line of child-process output delivered to
/// <see cref="ProcessLaunchConfig.OutputProgress"/> while the process runs.</summary>
/// <param name="Text">The line without its terminator. Censored exactly like the captured
/// streams.</param>
/// <param name="IsError"><see langword="true"/> for stderr, <see langword="false"/> for stdout.</param>
public readonly record struct ProcessOutputLine(string Text, bool IsError);

/// <summary>Result of a process execution.</summary>
public sealed record ProcessResult
{
    /// <summary>Whether the child process was started. False only when it could not be
    /// started (or the launch was cancelled before start).</summary>
    public bool Started { get; init; }

    /// <summary>Whether the run completed successfully. For a waited run this is
    /// <c>ExitCode == 0</c>. For a detached run it reflects a successful start — the game
    /// is still running, so its exit code is not observed.</summary>
    public bool Successful { get; init; }

    /// <summary>Process exit code. For a detached run, or when the process never started,
    /// this is the convention value 0 / -1 respectively — not a real exit code.</summary>
    public int ExitCode { get; init; }

    /// <summary>Captured stdout. Null when the process is launched detached or
    /// <see cref="ProcessLaunchConfig.CaptureOutput"/> is <see langword="false"/>.</summary>
    public string? Stdout { get; init; }

    /// <summary>Captured stderr. Null when the process is launched detached or
    /// <see cref="ProcessLaunchConfig.CaptureOutput"/> is <see langword="false"/>.</summary>
    public string? Stderr { get; init; }

    /// <summary>High-level error summary when the process cannot start or exits abnormally.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Wall-clock duration of the process execution (null if not measured).</summary>
    public TimeSpan? Duration { get; init; }
}

/// <summary>Launches and manages Java processes.</summary>
public interface IProcessLauncher
{
    /// <summary>Start process and wait for exit. Both stdout and stderr captured.
    /// With <see langword="false"/> for <paramref name="waitForExit"/> the process inherits
    /// the console and the method returns right after start — used for detached launches
    /// that must outlive the launcher process.</summary>
    Task<ProcessResult> RunAsync(ProcessLaunchConfig config, bool waitForExit = true,
        CancellationToken ct = default);

    /// <summary>Build command line for verification without executing. Implementations must
    /// apply <see cref="ProcessLaunchConfig.CensorFilter"/> before returning: the string is a
    /// preview surface and must not expose an access token embedded in an argument.</summary>
    string BuildCommandLine(ProcessLaunchConfig config);
}
