using ReLib.Engine.Abstractions.Process;

namespace ReLib.Engine.Abstractions.Launch;

/// <summary>
/// Fluent builder for <see cref="LaunchOptions"/>. Groups the per-launch knobs by
/// concern (memory, window, server, output, hooks) so call sites read as a pipeline.
/// Unset knobs stay <see langword="null"/> (the launch pipeline omits them).
/// </summary>
public sealed class LaunchOptionsBuilder
{
    private string? _maxMemory;
    private string? _initialMemory;
    private int? _windowWidth;
    private int? _windowHeight;
    private bool? _fullscreen;
    private string? _serverAddress;
    private ushort? _serverPort;
    private bool _quickPlayServer;
    private bool _allowPreinstalledLoader;
    private IProgress<ProcessOutputLine>? _outputProgress;
    private bool _captureOutput = true;
    private string? _preLaunchCommand;
    private string? _postExitCommand;
    private IReadOnlyDictionary<string, string>? _environment;

    /// <summary>JVM heap (-Xmx/-Xms). Values like "2G" or "512M"; null = omit.</summary>
    public LaunchOptionsBuilder Memory(string? maximum, string? initial = null)
    {
        _maxMemory = maximum;
        _initialMemory = initial;
        return this;
    }

    /// <summary>Window size (--width/--height) and optional fullscreen (--fullscreen).</summary>
    public LaunchOptionsBuilder Window(int? width = null, int? height = null, bool fullscreen = false)
    {
        _windowWidth = width;
        _windowHeight = height;
        // Reusing a builder and calling Window(..., fullscreen: false) must clear an earlier
        // true; leaving it set made the second Build() emit a flag the caller had just turned off.
        _fullscreen = fullscreen ? true : null;
        return this;
    }

    /// <summary>Server to auto-join (--server/--port). Port defaults to 25565 server-side; null = omit.</summary>
    public LaunchOptionsBuilder Server(string? address, ushort? port = null)
    {
        _serverAddress = address;
        _serverPort = port;
        return this;
    }

    /// <summary>Join with the modern <c>--quickPlayMultiplayer host[:port]</c> flag instead of the
    /// legacy <c>--server</c>/<c>--port</c> pair Minecraft removed in 1.20. The legacy pair stays the
    /// default.</summary>
    public LaunchOptionsBuilder QuickPlayServer(bool quickPlay = true)
    {
        _quickPlayServer = quickPlay;
        return this;
    }

    /// <summary>Stream stdout/stderr lines while the game runs. Null (the default) reports none.</summary>
    public LaunchOptionsBuilder OutputProgress(IProgress<ProcessOutputLine>? progress)
    {
        _outputProgress = progress;
        return this;
    }

    /// <summary>Retain captured stdout/stderr in the returned result. Default true; false keeps a
    /// long game session out of memory when the console is consumed through the live sink.</summary>
    public LaunchOptionsBuilder CaptureOutput(bool capture)
    {
        _captureOutput = capture;
        return this;
    }

    /// <summary>State that the loader's official installer already ran its processors for this
    /// instance. Required only for upstream Forge/NeoForge 1.13+ profiles, which ReLib refuses by
    /// default because it cannot produce the patched artifacts itself.</summary>
    public LaunchOptionsBuilder AllowPreinstalledLoader(bool allow = true)
    {
        _allowPreinstalledLoader = allow;
        return this;
    }

    /// <summary>Command to run before game launch. Exit code != 0 aborts launch.</summary>
    public LaunchOptionsBuilder PreLaunchCommand(string? command)
    {
        _preLaunchCommand = command;
        return this;
    }

    /// <summary>Command to run after game exits.</summary>
    public LaunchOptionsBuilder PostExitCommand(string? command)
    {
        _postExitCommand = command;
        return this;
    }

    /// <summary>Extra environment variables for the child process, keyed by variable name; null (the
    /// default) adds none. Merged onto the launcher's own environment when the process starts.</summary>
    public LaunchOptionsBuilder Environment(IReadOnlyDictionary<string, string>? environment)
    {
        _environment = environment;
        return this;
    }

    /// <summary>Build the immutable options record.</summary>
    public LaunchOptions Build() => new()
    {
        MaxMemory = _maxMemory,
        InitialMemory = _initialMemory,
        WindowWidth = _windowWidth,
        WindowHeight = _windowHeight,
        Fullscreen = _fullscreen,
        ServerAddress = _serverAddress,
        ServerPort = _serverPort,
        QuickPlayServer = _quickPlayServer,
        OutputProgress = _outputProgress,
        CaptureOutput = _captureOutput,
        AllowPreinstalledLoader = _allowPreinstalledLoader,
        PreLaunchCommand = _preLaunchCommand,
        PostExitCommand = _postExitCommand,
        Environment = _environment,
    };
}
