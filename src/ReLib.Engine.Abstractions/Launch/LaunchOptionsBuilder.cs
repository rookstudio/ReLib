namespace ReLib.Engine.Abstractions.Launch;

/// <summary>
/// Fluent builder for <see cref="LaunchOptions"/>. Groups the per-launch knobs by
/// concern (memory, window, server, hooks) so call sites read as a pipeline.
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
        if (fullscreen)
            _fullscreen = true;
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
        PreLaunchCommand = _preLaunchCommand,
        PostExitCommand = _postExitCommand,
        Environment = _environment,
    };
}
