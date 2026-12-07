using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Process;

namespace ReLib.Engine.Process;

/// <summary>Launches Java processes via System.Diagnostics.Process.</summary>
internal sealed class ProcessLauncher : IProcessLauncher
{
    private readonly ILogger? _logger;

    /// <param name="logger">Optional logger.</param>
    public ProcessLauncher(ILogger<ProcessLauncher>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>Start a Java process and (optionally) wait for exit with captured output.</summary>
    public async Task<ProcessResult> RunAsync(ProcessLaunchConfig config, bool waitForExit = true,
        CancellationToken ct = default)
    {
        var startTime = DateTime.UtcNow;
        _logger?.LogInformation("Starting Java process: {JavaPath} mainClass={MainClass}",
            config.JavaPath, config.MainClass);

        // Materialize the argument list once and reuse it for the Process.ArgumentList and the
        // debug-log command line.
        var args = BuildArgList(config);

        if (_logger?.IsEnabled(LogLevel.Debug) == true)
        {
            // The formatter applies CensorFilter. The access token is an argv value, so an
            // uncensored debug line would put it in every launcher log.
            _logger?.LogDebug("Full command line: {CommandLine}",
                FormatCommandLine(config, args));
        }

        var psi = new ProcessStartInfo
        {
            FileName = config.JavaPath,
            WorkingDirectory = config.WorkingDirectory,
            // Detached launches inherit the console: a piped stdout would fill its
            // buffer once we stop reading and block the game process.
            RedirectStandardOutput = waitForExit,
            RedirectStandardError = waitForExit,
            UseShellExecute = false,
        };

        // Use ArgumentList so each argument is passed and quoted individually by the runtime.
        // Never join into a single Arguments string — a lib path or a "--add-opens a/b=c" flag
        // with a space would otherwise be split or mangled before it reaches the JVM.
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        if (config.EnvironmentVariables != null)
        {
            foreach (var (key, value) in config.EnvironmentVariables)
                psi.EnvironmentVariables[key] = value;
        }

        using var process = new System.Diagnostics.Process { StartInfo = psi };

        // Handle pre-cancelled token upfront: registering ct.Kill would fire Kill()
        // synchronously before Start(), the Kill silently fails (process not started),
        // Start() would then run the child unmonitored with no Kill for later cancellation.
        if (ct.IsCancellationRequested)
        {
            _logger?.LogDebug("Launch cancelled before process started");
            return new ProcessResult
            {
                Started = false,
                Successful = false,
                ExitCode = -1,
                Stdout = "",
                Stderr = "Process launch cancelled.",
                ErrorMessage = "Process launch cancelled before start.",
                Duration = DateTime.UtcNow - startTime,
            };
        }

        // Register cancellation to kill the child process. Without this, cancellation
        // during WaitForExitAsync leaves an orphaned Java process running.
        using var cancelKill = ct.Register(() =>
        {
            try { process.Kill(); }
            catch (InvalidOperationException) { /* process already exited */ }
            catch (System.ComponentModel.Win32Exception) { /* process already exited */ }
        });

        if (!process.Start())
        {
            _logger?.LogError("Java process failed to start: {JavaPath}", config.JavaPath);
            return new ProcessResult
            {
                Started = false,
                Successful = false,
                ExitCode = -1,
                Stdout = "",
                Stderr = "Process failed to start.",
                ErrorMessage = $"Java process failed to start: {config.JavaPath}",
                Duration = DateTime.UtcNow - startTime,
            };
        }

        // Detached launch: the game must outlive this process. Return right after start
        // and let the child run as an orphan (Process.Dispose does not kill it).
        if (!waitForExit)
        {
            _logger?.LogInformation("Java process started detached (pid={Pid})", process.Id);
            return new ProcessResult
            {
                Started = true,
                Successful = true,
                ExitCode = 0,
                Stdout = null,
                Stderr = null,
                Duration = DateTime.UtcNow - startTime,
            };
        }

        // No CancellationToken on the pumps: after Kill() closes the pipes, the reads complete
        // via EOF naturally. Passing ct here would short-circuit a ReadAsync in
        // StreamReader when ct.IsCancellationRequested is true, throwing outside any catch below.
        // Capture is opt-out; the pumps always drain, because an undrained pipe blocks the game.
        var stdoutCapture = config.CaptureOutput ? new StringBuilder() : null;
        var stderrCapture = config.CaptureOutput ? new StringBuilder() : null;
        var stdoutTask = PumpAsync(
            process.StandardOutput, config, isError: false, stdoutCapture);
        var stderrTask = PumpAsync(
            process.StandardError, config, isError: true, stderrCapture);

        bool wasCancelled = false;
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            // process.Kill() already called by the cancellation registration.
            // The pumps complete via EOF once the killed process exits.
        }

        await stdoutTask.ConfigureAwait(false);
        await stderrTask.ConfigureAwait(false);
        var stdout = stdoutCapture == null ? null : config.Censor(stdoutCapture.ToString());
        var stderr = stderrCapture == null ? null : config.Censor(stderrCapture.ToString());
        var duration = DateTime.UtcNow - startTime;

        // Re-throw the cancellation so callers can distinguish cancellation from normal exit.
        // The pumps above complete via EOF because Kill() was already called, but the OCE
        // must still propagate to callers that rely on cancellation semantics.
        if (wasCancelled)
            throw new OperationCanceledException(ct);

        _logger?.LogInformation("Java process exited: exitCode={ExitCode} duration={Duration:F1}s",
            process.ExitCode, duration.TotalSeconds);

        if (process.ExitCode != 0)
        {
            var truncatedStderr = stderr?.Length > 500 ? stderr[..500] + "..." : stderr;
            _logger?.LogWarning("Java process non-zero exit: {ExitCode}. stderr={Stderr}",
                process.ExitCode, truncatedStderr);
        }

        return new ProcessResult
        {
            Started = true,
            Successful = process.ExitCode == 0,
            ExitCode = process.ExitCode,
            Stdout = stdout,
            Stderr = stderr,
            Duration = duration,
        };
    }

    /// <summary>Build the full command line for verification without executing. The result is
    /// safe to log or show: every <see cref="ProcessLaunchConfig.CensorFilter"/> key is replaced
    /// in the rendered text, so an access token in an argument never reaches a preview.</summary>
    public string BuildCommandLine(ProcessLaunchConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return FormatCommandLine(config, BuildArgList(config));
    }

    private static string FormatCommandLine(ProcessLaunchConfig config, string[] args)
    {
        var sb = new StringBuilder();
        sb.Append(EscapeArg(config.JavaPath));
        foreach (var arg in args)
            sb.Append(' ').Append(EscapeArg(arg));
        return config.Censor(sb.ToString());
    }

    /// <summary>Read one child stream to EOF, reporting complete lines as they arrive and
    /// optionally retaining the raw text. A single pump owns one stream, so its capture
    /// builder needs no synchronization; <see cref="ProcessLaunchConfig.OutputProgress"/> is
    /// shared between the two pumps and is documented as thread-safe.</summary>
    private async Task PumpAsync(
        StreamReader reader,
        ProcessLaunchConfig config,
        bool isError,
        StringBuilder? capture)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();

        while (true)
        {
            int read;
            try
            {
                read = await reader.ReadAsync(buffer.AsMemory(), CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (IOException)
            {
                // The process died with the pipe half-open; EOF is the same outcome for us.
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (read == 0)
                break;

            capture?.Append(buffer, 0, read);

            for (var i = 0; i < read; i++)
            {
                var ch = buffer[i];
                if (ch != '\n')
                {
                    line.Append(ch);
                    continue;
                }

                EmitLine(config, isError, line);
                line.Clear();
            }
        }

        if (line.Length > 0)
            EmitLine(config, isError, line);
    }

    private void EmitLine(ProcessLaunchConfig config, bool isError, StringBuilder line)
    {
        // A line terminator is not part of the reported text; a CR from CRLF is.
        if (line.Length > 0 && line[^1] == '\r')
            line.Length--;

        var text = config.Censor(line.ToString());

        if (config.OutputProgress is not { } progress)
            return;

        try
        {
            progress.Report(new ProcessOutputLine(text, isError));
        }
        catch (Exception ex)
        {
            // A console sink must not be able to fault the reader and strand the child's pipe.
            _logger?.LogWarning(ex, "Process output sink threw; continuing to drain the stream.");
        }
    }

    private static string[] BuildArgList(ProcessLaunchConfig config)
    {
        var args = new string[config.JvmArguments.Count + 1 + config.GameArguments.Count];
        var i = 0;
        foreach (var arg in config.JvmArguments)
            args[i++] = arg;
        args[i++] = config.MainClass;
        foreach (var arg in config.GameArguments)
            args[i++] = arg;
        return args;
    }

    private static string EscapeArg(string arg)
    {
        // Only quote arguments that need it (spaces, quotes, or empty string).
        if (arg.Length == 0)
            return "\"\"";

        if (!arg.Contains(' ', StringComparison.Ordinal)
            && !arg.Contains('"', StringComparison.Ordinal)
            && !arg.Contains('\t', StringComparison.Ordinal))
            return arg;

        // Escape backslashes before quotes and double-quote the argument.
        // This follows the MSDN convention for Windows command-line parsing:
        // 1. Backslashes before a quote are doubled.
        // 2. Quotes after backslashes are preceded by the doubled backslashes.
        // 3. Final backslashes are preserved.
        var escaped = new System.Text.StringBuilder(arg.Length + 2);
        escaped.Append('"');
        for (int i = 0; i < arg.Length; i++)
        {
            int backslashes = 0;
            while (i < arg.Length && arg[i] == '\\')
            {
                backslashes++;
                i++;
            }

            if (i >= arg.Length)
            {
                // End of string: double all backslashes (they precede nothing).
                escaped.Append('\\', backslashes * 2);
            }
            else if (arg[i] == '"')
            {
                // Backslashes before a quote: double them, then escape the quote.
                escaped.Append('\\', backslashes * 2 + 1);
                escaped.Append('"');
            }
            else
            {
                // Backslashes before a normal char: keep as-is.
                escaped.Append('\\', backslashes);
                escaped.Append(arg[i]);
            }
        }
        escaped.Append('"');
        return escaped.ToString();
    }
}
