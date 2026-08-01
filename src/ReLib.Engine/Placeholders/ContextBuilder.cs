using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Installer;
using ReLib.Engine.Launch;
using ReLib.Engine.Abstractions.Launch;

namespace ReLib.Engine.Placeholders;


/// <summary>Builds a fully populated PlaceholderContext from a resolved profile and config.
/// Does NOT resolve auth sessions — that is the caller's responsibility.</summary>
public class ContextBuilder : IContextBuilder
{
    /// <summary>Build a PlaceholderContext with all paths resolved, natives extracted, and assets reconstructed.</summary>
    public async Task<PlaceholderContext> BuildContext(
        LaunchProfile profile,
        PathsConfig paths,
        string version,
        AuthSession session,
        ContextBuilderOptions? options,
        CancellationToken ct)
    {
        // Build censor filter for log output. Skip empty values — an empty pattern
        // would make StringBuilder.Replace throw ArgumentException later, and there
        // is nothing to censor in an empty token (e.g. offline accounts).
        var censorFilter = new Dictionary<string, string>();
        if (!string.IsNullOrEmpty(session.AccessToken))
            censorFilter[session.AccessToken] = "<access_token>";
        if (!string.IsNullOrEmpty(session.Uuid))
            censorFilter[session.Uuid] = "<uuid>";

        PathUtils.EnsureDirectories(paths, version);
        var gameDir = PathUtils.ResolveGameDir(paths, version);
        var nativesDir = PathUtils.ResolveNativesDir(paths, gameDir);
        var assetsRoot = PathUtils.ResolveAssetsDir(paths, gameDir);

        // Pre-1.6 Minecraft expects flat filenames at --assetsDir, not the hash-based
        // objects/ layout. Point assets_root at virtual/{version}/legacy so the game finds
        // files by their original path names. Each version gets its own subdirectory to
        // prevent cross-version file conflicts (ReconstructVirtualAssetsAsync writes here).
        if (LegacyAssetIndex.IsLegacy(profile.AssetIndex))
            assetsRoot = Path.Combine(assetsRoot, "virtual", version, "legacy");

        // Pre-1.6 Minecraft reads window size from options.txt, not --width/--height.
        // Write it before launch so the game renders at the correct resolution.
        // Don't overwrite if file exists — user may have custom settings we shouldn't nuke.
        if (LegacyAssetIndex.IsLegacy(profile.AssetIndex))
            LegacyOptionsTxt.ApplyTo(gameDir, options);

        // Extra JVM arguments from memory config
        var extraJvm = new List<string>();
        if (options?.MaxMemory != null)
            extraJvm.Add($"-Xmx{options.MaxMemory}");
        if (options?.InitialMemory != null)
            extraJvm.Add($"-Xms{options.InitialMemory}");

        // Extra game arguments from window/server config
        // Each flag and value MUST be separate list elements — ProcessLauncher passes each
        // element as one ArgumentList entry. Bundling "--width 800" as a single string would
        // make the JVM see it as one unrecognized token.
        var extraGame = new List<string>();
        AddFlag(extraGame, "--width", options?.WindowWidth);
        AddFlag(extraGame, "--height", options?.WindowHeight);
        if (options?.Fullscreen == true)
            extraGame.Add("--fullscreen");
        if (options?.ServerAddress != null)
        {
            AddFlag(extraGame, "--server", options.ServerAddress);
            AddFlag(extraGame, "--port", options.ServerPort);
        }

        var libDir = paths.LibrariesDirectory
            ?? Path.Combine(PathUtils.ResolveGameDir(paths, version), "libraries");

        // NOTE: Native extraction is NOT done here — it runs in InstallService.InstallAsync
        // AFTER the download pipeline completes, ensuring the classifier JARs exist on disk.
        // See InstallService.cs for the native extraction call site.

        // Resolve the installer JAR path for ModLauncher (Forge/NeoForge) profiles.
        // The meta-launcher mapper injects -Dforgewrapper.installer=${forge_installer_path} into JvmArguments;
        // resolving it here lets the placeholder expansion replace it with the actual path at launch time.
        var installerJarPath = LibraryPathResolver.ResolveInstallerJarPath(
            profile.InstallerLibraries, libDir);

        // NOTE: -Djava.library.path is NOT added here — ProfileMerger already injects
        // "-Djava.library.path=${natives_directory}" into the profile's JvmArguments, and
        // the PlaceholderResolver resolves the placeholder to the resolved natives dir at
        // launch time. Adding a second copy here would produce duplicate -D entries.

        return new PlaceholderContext
        {
            Player = new PlayerPlaceholders
            {
                Name = session.Username,
                Uuid = session.Uuid,
                AccessToken = session.AccessToken,
                UserType = session.UserType ?? "mojang",
            },
            Version = new VersionPlaceholders
            {
                Name = version,
                Type = DeriveVersionType(version, profile.AssetIndex),
            },
            GamePaths = new GamePathsPlaceholders
            {
                GameDirectory = gameDir,
                AssetsRoot = assetsRoot,
                AssetsIndexName = profile.AssetIndex?.Id ?? version,
                NativesDirectory = nativesDir,
                LibraryDirectory = Path.GetFullPath(libDir),
                Classpath = null,
                ModulePath = null,
                ClientJarPath = profile.ClientJarUrl != null
                    ? Path.GetFullPath(Path.Combine(gameDir, $"{version}.jar"))
                    : null,
            },
            Launcher = new LauncherPlaceholders(),
            Runtime = new RuntimePlaceholders
            {
                ExtraJvmArguments = extraJvm.Count > 0 ? extraJvm.AsReadOnly() : null,
                ExtraGameArguments = extraGame.Count > 0 ? extraGame.AsReadOnly() : null,
                CensorFilter = censorFilter.Count > 0 ? censorFilter.AsReadOnly() : null,
                ForgeInstallerPath = installerJarPath,
            },
        };
    }

    private static void AddFlag(List<string> args, string flag, int? value)
    {
        if (value.HasValue) { args.Add(flag); args.Add(value.Value.ToString()); }
    }

    private static void AddFlag(List<string> args, string flag, ushort? value)
    {
        if (value.HasValue) { args.Add(flag); args.Add(value.Value.ToString()); }
    }

    private static void AddFlag(List<string> args, string flag, string? value)
    {
        if (value != null) { args.Add(flag); args.Add(value); }
    }

    /// <summary>Derive the Minecraft version type from version name and asset index.
    /// Uses the version string pattern first; falls back to the asset index for
    /// legacy detection.</summary>
    private static string DeriveVersionType(string version, AssetEntry? assetIndex)
    {
        // Legacy checks from asset index
        if (LegacyAssetIndex.IsLegacy(assetIndex))
            return "legacy";

        // Weekly snapshots: 2-digit year + w + week + letter (e.g. "24w14a")
        if (char.IsDigit(version[0]) && version.Contains('w', StringComparison.Ordinal))
            return "snapshot";

        // Pre-releases: "1.21-pre1", "1.21-rc1", etc.
        if (version.Contains("-pre", StringComparison.Ordinal) ||
            version.Contains("-rc", StringComparison.Ordinal))
            return "snapshot";

        return "release";
    }
}
