using ReLib;
using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;

namespace ReLib.Samples.ConsoleLauncher.Launcher;

using Cli;
using Sources;

/// <summary>
/// REFERENCE: Shows how to configure and create a <see cref="ReLibClient"/> from user-facing options.
/// Copy this file (and <c>SourceFactory.cs</c>) into your own launcher project to get started.
/// </summary>
internal static class ReLibSetup
{
    /// <summary>Create a fully-configured <see cref="ReLibClient"/> from CLI options.
    /// The returned <paramref name="options"/> is the raw <see cref="ReLibClientOptions"/>
    /// for inspection; <paramref name="paths"/> is the per-operation filesystem layout the
    /// caller passes to install/launch calls (paths are per call, never baked into the client).</summary>
    public static ReLibClient CreateClient(CliOptions opts, out ReLibClientOptions options, out PathsConfig paths)
    {
        // ── HTTP ────────────────────────────────────────────────
        // Shared HttpClient with a generous timeout. Re-use across
        // meta-source and downloader to share connection pooling.
        var http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60),
        };

        // ── Meta source ─────────────────────────────────────────
        // Resolves Minecraft version metadata. Meta-launcher index
        // is the default (covers vanilla + all mod loaders).
        // Mojang source = vanilla only. Upstream source = piston-meta + loader APIs.
        var metaSource = SourceFactory.CreateSource(opts.Source, http);

        // ── Paths ────────────────────────────────────────────────
        // Reference structure — shared resources at top level,
        // per-version state inside instances/{version}:
        //
        //   sample_launcher/
        //     assets/               — shared game assets (indexes/ + objects/)
        //     cache/meta/           — metadata JSON cache (ReLibClientFactory's CachingMetaSource)
        //     libraries/            — library JARs (shared across versions)
        //     runtime/              — downloaded Java runtimes (per-requirement)
        //     instances/{version}/
        //       minecraft.jar       — (patched) client JAR
        //       natives/            — extracted native .so/.dll
        //       config/             — mod/loader configuration
        //       mods/
        //       crash-reports/
        //       logs/
        var baseDir = Path.Combine(Environment.CurrentDirectory, "sample_launcher");
        var versionDir = Path.Combine(baseDir, "instances", opts.McVersion);

        paths = new PathsConfig
        {
            GameDirectory = versionDir,
            LibrariesDirectory = Path.Combine(baseDir, "libraries"),
            NativesDirectory = Path.Combine(versionDir, "natives"),
            AssetsDirectory = Path.Combine(baseDir, "assets"),
            RuntimeDirectory = Path.Combine(baseDir, "runtime"),
        };

        // ── Auth ─────────────────────────────────────────────────
        // Offline session by default (--username Player, no token).
        // Replace with MicrosoftOAuthAuthenticator for real auth.
        var auth = new AuthConfig
        {
            Session = new AuthSession
            {
                Username = "Player",
                AccessToken = "offline",
                Uuid = "00000000-0000-0000-0000-000000000000",
                UserType = "mojang",
            },
        };

        // ── Assemble structural options ──────────────────────────
        // Structural knobs only (fixed for the client's lifetime): meta source + cache dir,
        // Java locator/source, launch pipeline infra, auth. Per-op knobs (install
        // concurrency/retries, launch memory/window/hooks) go to the individual calls.
        options = new ReLibClientOptions
        {
            Meta = new MetaConfig
            {
                Source = metaSource,
                CacheDirectory = Path.Combine(baseDir, "cache", "meta"),
            },
            Java = new JavaConfig(),
            Launch = new LaunchPipelineConfig(),
            Auth = auth,
            HttpClient = http,
        };

        // ── Client ───────────────────────────────────────────────
        // ReLibClient is the single entry point for all operations:
        //   client.ResolveAsync(...)   → dependency graph + merge
        //   client.InstallAsync(...)   → download + verify
        //   client.LaunchAsync(...)    → resolve Java → build context → dispatch tier
        return ReLibClientFactory.Create(options);
    }

    /// <summary>Per-launch knobs from CLI options (memory/window/server/pre/post hooks).</summary>
    public static LaunchOptions CreateLaunchOptions(CliOptions opts)
        => new LaunchOptionsBuilder()
            .Memory(opts.Memory)
            .Window(opts.Width, opts.Height, fullscreen: opts.Fullscreen == true)
            .Server(opts.Server, opts.Port)
            .PreLaunchCommand(opts.PreLaunchCommand)
            .PostExitCommand(opts.PostExitCommand)
            .Build();
}
