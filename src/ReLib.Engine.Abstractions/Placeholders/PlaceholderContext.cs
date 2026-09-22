namespace ReLib.Engine.Abstractions.Placeholders;

/// <summary>Player/account placeholders (${auth_player_name}, ${auth_uuid}, ...).</summary>
public sealed record PlayerPlaceholders
{
    /// <summary>Player display name.</summary>
    public required string Name { get; init; }

    /// <summary>Player UUID (dashed format).</summary>
    public string? Uuid { get; init; }

    /// <summary>Session access token.</summary>
    public string? AccessToken { get; init; }

    /// <summary>Account type (e.g. "mojang", "msa").</summary>
    public string? UserType { get; init; }

    /// <summary>Base64-encoded user properties blob.</summary>
    public string? UserProperties { get; init; }

    /// <summary>Launcher/session client id forwarded to Mojang telemetry as ${clientid}.
    /// Every 1.13+ manifest declares <c>--clientId ${clientid}</c> unconditionally; an MSA
    /// provider fills this from its login bootstrap, and it stays null for offline accounts
    /// (the resolver then substitutes an empty string rather than leaking the literal token).</summary>
    public string? ClientId { get; init; }
}

/// <summary>Filesystem path placeholders (${game_directory}, ${assets_root}, ...).</summary>
public sealed record GamePathsPlaceholders
{
    /// <summary>Game (instance) directory — the process working directory.</summary>
    public required string GameDirectory { get; init; }

    /// <summary>Assets root directory (…/assets).</summary>
    public required string AssetsRoot { get; init; }

    /// <summary>Asset index name (e.g. "1.21").</summary>
    public required string AssetsIndexName { get; init; }

    /// <summary>Natives (extracted native libraries) directory.</summary>
    public required string NativesDirectory { get; init; }

    /// <summary>Libraries directory (…/libraries).</summary>
    public string? LibraryDirectory { get; init; }

    /// <summary>Resolved launch classpath.</summary>
    public string? Classpath { get; init; }

    /// <summary>Classpath separator for the current OS.</summary>
    public string? ClasspathSeparator { get; init; }

    /// <summary>Path to the main client JAR.</summary>
    public string? ClientJarPath { get; init; }

    /// <summary>Java module path (-p), when the launch tier uses one.</summary>
    public string? ModulePath { get; init; }
}

/// <summary>Version placeholders (${version_name}, ${version_type}, ...).</summary>
public sealed record VersionPlaceholders
{
    /// <summary>Version name (e.g. "1.21.8").</summary>
    public required string Name { get; init; }

    /// <summary>Release type (e.g. "release", "snapshot").</summary>
    public string? Type { get; init; }

    /// <summary>Launcher profile id passed to the game.</summary>
    public string? ProfileId { get; init; }
}

/// <summary>Launcher identification placeholders (${launcher_name}, ${launcher_version}).</summary>
public sealed record LauncherPlaceholders
{
    /// <summary>Launcher name reported to Mojang services.</summary>
    public string? Name { get; init; }

    /// <summary>Launcher version reported to Mojang services.</summary>
    public string? Version { get; init; }
}

/// <summary>Runtime placeholders resolved at launch time (Java path, extra args, censor filter).</summary>
public sealed record RuntimePlaceholders
{
    /// <summary>Explicit Java executable path; when null the engine locates/installs a runtime.</summary>
    public string? JavaPath { get; init; }

    /// <summary>Path to the loader installer JAR consumed by the ModLauncher tier (ForgeWrapper).</summary>
    public string? ForgeInstallerPath { get; init; }

    /// <summary>Extra JVM arguments appended after placeholder resolution.</summary>
    public IReadOnlyList<string>? ExtraJvmArguments { get; init; }

    /// <summary>Extra game arguments appended after placeholder resolution.</summary>
    public IReadOnlyList<string>? ExtraGameArguments { get; init; }

    /// <summary>Key → replacement pairs used to censor process output (e.g. access tokens).</summary>
    public IReadOnlyDictionary<string, string>? CensorFilter { get; init; }
}

/// <summary>Context for placeholder substitution.
/// Filled from AuthSession + game directory paths + version metadata.</summary>
public sealed record PlaceholderContext
{
    /// <summary>Player/account placeholders.</summary>
    public required PlayerPlaceholders Player { get; init; }

    /// <summary>Filesystem path placeholders.</summary>
    public required GamePathsPlaceholders GamePaths { get; init; }

    /// <summary>Version placeholders.</summary>
    public required VersionPlaceholders Version { get; init; }

    /// <summary>Launcher identification placeholders.</summary>
    public LauncherPlaceholders Launcher { get; init; } = new();

    /// <summary>Runtime placeholders resolved at launch time.</summary>
    public RuntimePlaceholders Runtime { get; init; } = new();
}
