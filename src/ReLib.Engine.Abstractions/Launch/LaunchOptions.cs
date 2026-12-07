using System.Globalization;
using ReLib.Engine.Abstractions.Process;

namespace ReLib.Engine.Abstractions.Launch;

/// <summary>
/// Per-launch knobs. Passed per call to the launch pipeline — the caller decides
/// freshness. Deliberately flat: every knob is a scalar or a caller-provided callback, so the
/// contract layer needs no types from the facade and a caller can build one from whatever shape
/// its own settings happen to have.
/// </summary>
public sealed record LaunchOptions
{
    /// <summary>-Xmx value (e.g. "2G"), null = skip.</summary>
    public string? MaxMemory { get; init; }

    /// <summary>-Xms value (e.g. "1G"), null = skip.</summary>
    public string? InitialMemory { get; init; }

    /// <summary>Window width in pixels (--width); null = omit.</summary>
    public int? WindowWidth { get; init; }

    /// <summary>Window height in pixels (--height); null = omit.</summary>
    public int? WindowHeight { get; init; }

    /// <summary>Start fullscreen (--fullscreen); null = omit.</summary>
    public bool? Fullscreen { get; init; }

    /// <summary>Server address to auto-join (--server or --quickPlayMultiplayer, see
    /// <see cref="QuickPlayServer"/>); null = omit.</summary>
    public string? ServerAddress { get; init; }

    /// <summary>Server port (--port or the port in the --quickPlayMultiplayer address); null =
    /// omit.</summary>
    public ushort? ServerPort { get; init; }

    /// <summary>Emit the modern join flag (<c>--quickPlayMultiplayer host[:port]</c>) instead of the
    /// legacy <c>--server</c>/<c>--port</c> pair Minecraft removed in 1.20 (23w14a). Only meaningful
    /// when <see cref="ServerAddress"/> is set. Defaults to <see langword="false"/> because the
    /// legacy pair is what pre-1.20 clients still read.</summary>
    public bool QuickPlayServer { get; init; }

    /// <summary>Optional sink for stdout/stderr lines while the game runs. The launch pipeline
    /// copies it onto the assembled <see cref="Process.ProcessLaunchConfig"/>; a detached launch
    /// ignores it. See <see cref="ProcessOutputLine"/> for the thread-safety contract.</summary>
    public IProgress<ProcessOutputLine>? OutputProgress { get; init; }

    /// <summary>Whether the waited launch retains stdout/stderr in <see cref="Process.ProcessResult"/>.
    /// Default <see langword="true"/>; set <see langword="false"/> for a long game session whose
    /// console is consumed only through <see cref="OutputProgress"/>.</summary>
    public bool CaptureOutput { get; init; } = true;

    /// <summary>Set when the loader's official installer already ran its processors for this
    /// instance. ReLib does not execute Forge/NeoForge processors, and a profile that needs them
    /// is refused by default rather than started against missing patched artifacts. Setting this
    /// states that the caller installed the loader itself; it does not verify that claim.</summary>
    public bool AllowPreinstalledLoader { get; init; }

    /// <summary>Command to run before game launch. Exit code != 0 aborts launch.</summary>
    public string? PreLaunchCommand { get; init; }

    /// <summary>Command to run after game exits.</summary>
    public string? PostExitCommand { get; init; }

    /// <summary>Extra environment variables for the child process, keyed by variable name; null (the
    /// default) adds none. These are merged onto the launcher's own environment when the process
    /// starts, so a caller can hand the game the variables its settings declare without the contract
    /// layer knowing where they came from. Unlike the memory and window knobs these are not turned
    /// into arguments — they reach <see cref="Process.ProcessLaunchConfig.EnvironmentVariables"/>
    /// directly.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>The extra JVM arguments these knobs contribute — the heap bounds
    /// (<c>-Xmx</c>/<c>-Xms</c>), in profile order, or an empty list when neither is set.
    ///
    /// <para>This is the one place the memory knobs turn into arguments, so a caller that assembles
    /// its own <see cref="Placeholders.PlaceholderContext"/> instead of going through the context
    /// builder still applies exactly the same flags rather than reimplementing them. The pipeline
    /// appends these after the profile's own JVM arguments, so a value here overrides a default the
    /// profile declared earlier.</para></summary>
    public IReadOnlyList<string> ToJvmArguments()
    {
        var args = new List<string>(2);
        if (MaxMemory != null)
            args.Add($"-Xmx{MaxMemory}");
        if (InitialMemory != null)
            args.Add($"-Xms{InitialMemory}");
        return args;
    }

    /// <summary>The extra game arguments these knobs contribute — window size, fullscreen and the
    /// server to auto-join — or an empty list when none is set.
    ///
    /// <para>Each flag and its value are separate elements because a process launcher passes every
    /// element as one argument: bundling <c>"--width 800"</c> into a single string would reach the
    /// game as one unrecognized token. <c>--port</c> is emitted only alongside a <c>--server</c>, the
    /// only context in which the game reads it, and the whole join flag shape follows
    /// <see cref="QuickPlayServer"/>.</para></summary>
    public IReadOnlyList<string> ToGameArguments()
    {
        var args = new List<string>(6);
        AddFlag(args, "--width", WindowWidth);
        AddFlag(args, "--height", WindowHeight);
        if (Fullscreen == true)
            args.Add("--fullscreen");
        if (ServerAddress != null)
        {
            if (QuickPlayServer)
            {
                args.Add("--quickPlayMultiplayer");
                args.Add(QuickPlayAddress());
            }
            else
            {
                args.Add("--server");
                args.Add(ServerAddress);
                if (ServerPort is { } port)
                {
                    args.Add("--port");
                    args.Add(port.ToString(CultureInfo.InvariantCulture));
                }
            }
        }
        return args;
    }

    /// <summary>The <c>--quickPlayMultiplayer</c> address: <c>host</c> or <c>host:port</c>, with an
    /// unbracketed IPv6 literal wrapped in brackets so its own colons survive the join. An address
    /// that already carries a port is forwarded as-is instead of growing a second <c>:port</c>.</summary>
    private string QuickPlayAddress()
    {
        var address = ServerAddress!;

        // Bracketed IPv6: "[::1]" is a host, "[::1]:25565" already carries its port.
        if (address.StartsWith('['))
        {
            if (address.Contains("]:", StringComparison.Ordinal) || ServerPort is null)
                return address;
            return $"{address}:{ServerPort.Value.ToString(CultureInfo.InvariantCulture)}";
        }

        var colons = address.Count(static c => c == ':');
        if (colons > 1)
        {
            // Bare IPv6 literal; its colons are not a port separator.
            address = $"[{address}]";
            return ServerPort is { } port
                ? $"{address}:{port.ToString(CultureInfo.InvariantCulture)}"
                : address;
        }

        // One colon is already host:port. Forward it untouched rather than emitting a second port.
        if (colons == 1)
            return address;

        return ServerPort is { } barePort
            ? $"{address}:{barePort.ToString(CultureInfo.InvariantCulture)}"
            : address;
    }

    private static void AddFlag(List<string> args, string flag, int? value)
    {
        if (value is { } number)
        {
            args.Add(flag);
            args.Add(number.ToString(CultureInfo.InvariantCulture));
        }
    }
}
