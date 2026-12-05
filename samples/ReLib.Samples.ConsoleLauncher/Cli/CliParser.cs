namespace ReLib.Samples.ConsoleLauncher.Cli;

/// <summary>Parses command-line arguments into <see cref="CliOptions"/>.</summary>
internal static class CliParser
{
    /// <summary>Parse CLI arguments. Exits the process on critical errors.</summary>
    public static CliOptions Parse(string[] args)
    {
        var mcVersion = "1.20.4";
        string? loader = null;
        var source = SourceKind.Prism;
        var memory = "2G";
        int? width = null;
        int? height = null;
        bool? fullscreen = null;
        string? server = null;
        ushort? port = null;
        string? preLaunch = null;
        string? postExit = null;
        var printHelp = false;
        var mode = LaunchMode.Launch;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];

            // Value-taking options: consume the next token, fail cleanly when missing
            // (a trailing option must not be reported as "Unknown option").
            string Value(string option)
            {
                if (i + 1 >= args.Length)
                    return Fail<string>($"Missing value for {option}");
                return args[++i];
            }

            switch (arg)
            {
                case "--mc":
                    mcVersion = Value(arg);
                    break;
                case "--loader":
                    loader = Value(arg);
                    break;
                case "--source":
                    source = Value(arg) switch
                    {
                        "metalauncher" or "MetaLauncher" or "prism" or "Prism" => SourceKind.Prism,
                        "mojang" or "Mojang" => SourceKind.Mojang,
                        "upstream" or "Upstream" => SourceKind.Upstream,
                        var v => Fail<SourceKind>($"Unknown source: {v} (expected metalauncher, mojang, or upstream)"),
                    };
                    break;
                case "--memory":
                    memory = Value(arg);
                    break;
                case "--width":
                    if (!int.TryParse(Value(arg), out var widthValue) || widthValue <= 0)
                        return Fail<CliOptions>($"Invalid value for --width: '{args[i]}' (expected a positive integer)");
                    width = widthValue;
                    break;
                case "--height":
                    if (!int.TryParse(Value(arg), out var heightValue) || heightValue <= 0)
                        return Fail<CliOptions>($"Invalid value for --height: '{args[i]}' (expected a positive integer)");
                    height = heightValue;
                    break;
                case "--fullscreen":
                    fullscreen = true;
                    break;
                case "--server":
                    server = Value(arg);
                    break;
                case "--port":
                    if (!ushort.TryParse(Value(arg), out var portValue))
                        return Fail<CliOptions>($"Invalid value for --port: '{args[i]}' (expected 0-65535)");
                    port = portValue;
                    break;
                case "--prelaunch":
                    preLaunch = Value(arg);
                    break;
                case "--postexit":
                    postExit = Value(arg);
                    break;
                case "--list":
                    mode = LaunchMode.List;
                    break;
                case "--print":
                    mode = LaunchMode.Print;
                    break;
                case "--help":
                case "-h":
                case "/?":
                    printHelp = true;
                    break;
                default:
                    Fail<CliOptions>($"Unknown option: {arg}");
                    break;
            }
        }

        // --server without --port auto-joins the standard Minecraft port (documented default)
        if (server != null && port == null)
            port = 25565;

        return new CliOptions
        {
            McVersion = mcVersion,
            Source = source,
            Loader = loader,
            Memory = memory,
            Width = width,
            Height = height,
            Fullscreen = fullscreen,
            Server = server,
            Port = port,
            PreLaunchCommand = preLaunch,
            PostExitCommand = postExit,
            Mode = mode,
            PrintHelp = printHelp,
        };

        // Report a usage error (message + help) and exit — the documented behavior for
        // critical parse failures. Typed so it can serve as a switch-expression arm.
        T Fail<T>(string message)
        {
            Console.Error.WriteLine(message);
            PrintHelp(Console.Error);
            Environment.Exit(1);
            return default!; // Unreachable — Environment.Exit never returns
        }
    }

    /// <summary>Print usage information.</summary>
    public static void PrintHelp(TextWriter writer)
    {
        writer.WriteLine("""
            Usage: ReLib.Samples.ConsoleLauncher [options]

            Game:
              --mc <version>              Minecraft version (default: 1.20.4)
              --loader <uid:version>      Loader (e.g. net.minecraftforge:47.4.21)
              --source <name>             Meta source: metalauncher (default; prism is an alias), mojang, upstream
              --list                      List available Minecraft versions and exit

            JVM:
              --memory <size>             Max heap (default: 2G)

            Window:
              --width <px>                Window width
              --height <px>               Window height
              --fullscreen                Fullscreen mode

            Server:
              --server <address>          Auto-join server address
              --port <port>               Auto-join server port (default: 25565)

            Hooks:
              --prelaunch <cmd>           Shell command run before the game
              --postexit <cmd>            Shell command run after the game exits

            Mode:
              --print                     Resolve + print JVM command without launching

            Help:
              --help, -h, /?              Show this help
            """);
    }
}
