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

    /// <summary>Key-value pairs of strings to censor from log output. Key → replacement.</summary>
    public IReadOnlyDictionary<string, string>? CensorFilter { get; init; }
}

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

    /// <summary>Captured stdout. Null when the process is launched detached.</summary>
    public string? Stdout { get; init; }

    /// <summary>Captured stderr. Null when the process is launched detached.</summary>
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
    Task<ProcessResult> RunAsync(ProcessLaunchConfig config, CancellationToken ct = default,
        bool waitForExit = true);

    /// <summary>Build command line (for verification without executing).</summary>
    string BuildCommandLine(ProcessLaunchConfig config);
}
