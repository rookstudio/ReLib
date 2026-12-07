using FluentAssertions;
using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Evaluation;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.TestKit.Builders;
using ReLib.TestKit.Fakes;

namespace ReLib.Tests;

/// <summary>End-to-end golden tests: seeded metadata → resolve → merge → context → full argv.
///
/// <para>These pin the <em>whole</em> command line, not fragments. A launcher's output is a single
/// string the JVM either accepts or rejects, and every historical launch bug in this library
/// (native-only JARs on the classpath, <c>${game_assets}</c> spelled as <c>${assets_root}</c>,
/// legacy flags silently dropped when two components both declared them, <c>${launcher_name}</c>
/// reaching the JVM literally) was invisible to unit tests that only checked one stage. One golden
/// per launch tier and per asset layout is the cheapest place to catch a regression in any of the
/// five stages at once.</para>
///
/// <para>Everything here is host-independent by construction: a fixed <see cref="EvaluationContext"/>
/// rather than the real OS, <c>Runtime.JavaPath</c> pre-set so no runtime is located or downloaded,
/// a per-test temp tree, and no trait whose effect depends on the running platform.</para></summary>
public sealed class GoldenCommandLineTests : IDisposable
{
    private const string JavaPath = "/opt/jdk21/bin/java";
    private const string Uuid = "11111111-2222-3333-4444-555555555555";
    private const string Token = "TOKEN123";

    /// <summary>Fixed platform for every golden. Using the real OS would make the expected argv
    /// differ per CI runner, which is the one thing a golden must never do.</summary>
    private static readonly EvaluationContext Linux = new()
    {
        OsName = "linux",
        OsArch = "x64",
        OsVersion = "6.1.0",
    };

    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "relib-golden", Guid.NewGuid().ToString("N"));

    private string GameDir => Path.Combine(_root, "instance");
    private string LibDir => Path.Combine(_root, "libraries");
    private string NativesDir => Path.Combine(GameDir, "natives");
    private string AssetsDir => Path.Combine(GameDir, "assets");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A leaked temp tree is not worth failing a test over.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // ────────────────────────────── harness ──────────────────────────────

    private static AuthSession Session(string userType = "mojang") => new()
    {
        Uuid = Uuid,
        Username = "Notch",
        AccessToken = Token,
        UserType = userType,
    };

    private static AssetEntry Assets(string id) => new()
    {
        Id = id,
        Sha1 = new string('a', 40),
        Size = 1,
        TotalSize = 1,
        Url = $"https://example.invalid/assets/{id}.json",
    };

    private static LibraryEntry Maven(string coordinate) =>
        new() { Name = coordinate, MavenBaseUrl = "https://libraries.minecraft.net/" };

    private static LibraryEntry Direct(string coordinate) =>
        new() { Name = coordinate, Url = $"https://example.invalid/{coordinate}.jar" };

    /// <summary>A native-only artifact: classifier JARs only, no main JAR to put on the classpath.
    /// jinput-platform and lwjgl-platform are the real-world instances.</summary>
    private static LibraryEntry NativeOnly(string coordinate) => new()
    {
        Name = coordinate,
        Natives = new NativeLibrarySpec
        {
            Natives = new Dictionary<string, string>
            {
                ["linux"] = "natives-linux",
                ["windows"] = "natives-windows",
                ["osx"] = "natives-osx",
            },
        },
    };

    private ReLibClient CreateClient(params MetaComponent[] components)
    {
        var source = new InMemoryMetaSource();
        source.AddRange(components);

        // CacheDirectory must be set: the factory wraps every source in a CachingMetaSource and
        // otherwise defaults to ./cache/meta, i.e. it would write into the test working directory.
        return ReLibClientFactory.Create(new ReLibClientOptions
        {
            Meta = new MetaConfig
            {
                Source = source,
                CacheDirectory = Path.Combine(_root, "metacache"),
            },
            Java = new JavaConfig { Locator = new FixedJavaLocator() },
            Auth = new AuthConfig(),
        });
    }

    private sealed class FixedJavaLocator : IJavaRuntimeLocator
    {
        private static readonly JavaRuntimeResult Runtime = new()
        {
            JavaPath = JavaPath,
            Version = "21.0.0",
            MajorVersion = 21,
        };

        public Task<JavaRuntimeResult?> InspectAsync(
            string javaPath,
            CancellationToken ct = default) =>
            Task.FromResult<JavaRuntimeResult?>(javaPath == JavaPath ? Runtime : null);

        public Task<JavaRuntimeResult?> FindAnyAsync(CancellationToken ct = default) =>
            Task.FromResult<JavaRuntimeResult?>(Runtime);

        public Task<JavaRuntimeResult?> FindAsync(
            JavaRequirement requirement,
            CancellationToken ct = default) => Task.FromResult<JavaRuntimeResult?>(Runtime);
    }

    // mcVersion: the Minecraft version, when the resolved root is a loader. The context builder
    // names the client JAR and fills ${version_name} from it, so a loader root has to pass the game
    // version it resolved against rather than its own.
    private async Task<(LaunchProfile Profile, string CommandLine)> BuildAsync(
        ReLibClient client,
        string uid,
        string version,
        AuthSession session,
        LaunchOptions? options = null,
        LauncherPlaceholders? launcher = null,
        string? mcVersion = null)
    {
        var profile = await client.ResolveAsync(uid, version, Linux);

        var paths = new PathsConfig { GameDirectory = GameDir, LibrariesDirectory = LibDir };
        var context = await client.BuildContextAsync(
            profile, session, mcVersion ?? version, paths, options);

        // Pre-set JavaPath: the explicit target is inspected through the fixed locator, so these
        // goldens prove exact-target flow without touching the host or downloading a runtime.
        context = context with { Runtime = context.Runtime with { JavaPath = JavaPath } };
        if (launcher != null) context = context with { Launcher = launcher };

        var commandLine = await client.BuildCommandLineAsync(profile, context);
        return (profile, commandLine);
    }

    // ─────────────────────── expected-string helpers ───────────────────────

    /// <summary>Mirror of ProcessLauncher.EscapeArg for the token shapes these goldens produce.
    /// Deliberately simplified — none of our tokens contains a quote or a backslash-before-quote.
    /// The full MSDN convention has its own exact-expectation tests in ProcessLauncherTests.</summary>
    private static string Q(string token) =>
        token.Length == 0 ? "\"\""
        : token.Contains(' ', StringComparison.Ordinal)
            || token.Contains('"', StringComparison.Ordinal)
            || token.Contains('\t', StringComparison.Ordinal) ? '"' + token + '"'
        : token;

    private static string Cmd(params string[] tokens) => string.Join(' ', tokens.Select(Q));

    private string Lib(params string[] segments) =>
        Path.Combine([LibDir, .. segments]);

    private static string Cp(params string[] entries) =>
        string.Join(Path.PathSeparator, entries);

    private string ClientJar(string version) => Path.Combine(GameDir, $"{version}.jar");

    /// <summary>The three natives properties ProfileMerger appends to every profile's JVM args.</summary>
    private string[] NativesProps() =>
    [
        $"-Djava.library.path={NativesDir}",
        $"-Dorg.lwjgl.system.SharedLibraryExtractPath={NativesDir}",
        $"-Dio.netty.native.workdir={NativesDir}",
    ];

    // ══════════════════════════════ goldens ══════════════════════════════

    /// <summary>1.5.2 — the oldest layout. Three things are load-bearing here: assets map to
    /// <c>&lt;gameDir&gt;/resources</c> (MapToResources), <c>--assetsDir</c>'s value is spelled
    /// <c>${game_assets}</c> rather than <c>${assets_root}</c>, and the profile carries a
    /// native-only <c>lwjgl-platform</c> that must NOT appear on the classpath.</summary>
    [Fact]
    public async Task Golden_Vanilla_1_5_2_MapsAssetsToResources_AndKeepsNativeOnlyOffClasspath()
    {
        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.5.2").WithKind(ComponentKind.Game).WithOrder(0)
            .WithTraits("legacyLaunch")
            .WithAssetEntry(Assets("pre-1.6"))
            .WithMainJarUrl("https://example.invalid/1.5.2.jar")
            .WithLegacyArguments(
                "${auth_player_name} ${auth_session} --gameDir ${game_directory} --assetsDir ${game_assets}")
            .WithLibraries(
                Maven("org.lwjgl.lwjgl:lwjgl:2.9.0"),
                NativeOnly("org.lwjgl.lwjgl:lwjgl-platform:2.9.0"),
                Maven("net.java.jinput:jinput:2.0.5"))
            .Build();

        using var client = CreateClient(vanilla);
        var (profile, cmd) = await BuildAsync(client, "net.minecraft", "1.5.2", Session());

        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "lwjgl", "2.9.0", "lwjgl-2.9.0.jar"),
            Lib("net", "java", "jinput", "jinput", "2.0.5", "jinput-2.0.5.jar"),
            ClientJar("1.5.2"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-cp", classpath,
            .. NativesProps(),
            // No MainClass declared + the legacyLaunch trait ⇒ merger picks the pre-1.6 entry point.
            "net.minecraft.client.Minecraft",
            "Notch", "token:<access_token>:<uuid>",
            "--gameDir", GameDir,
            "--assetsDir", Path.Combine(GameDir, "resources"),
        ]));

        // The native-only entry is still part of the profile (the downloader needs it for natives
        // extraction) — it is only the classpath it must stay out of.
        profile.Libraries.Should().Contain(l => l.Name == "org.lwjgl.lwjgl:lwjgl-platform:2.9.0",
            "native-only artifacts are still downloaded and extracted");
        cmd.Should().NotContain("lwjgl-platform",
            "a native-only artifact has no main JAR, so putting it on -cp points the JVM at a file that will never exist");
    }

    /// <summary>1.5.2 through the <emphasis>Upstream</emphasis> shape: the same launch as the
    /// golden above, but with the component exactly as <c>PistonComponentMapper</c> emits it —
    /// MainClass declared (the old entry point comes from the piston json, not from the
    /// legacyLaunch trait fallback), <emphasis>no</emphasis> traits (piston manifests carry none),
    /// and a native-only lwjgl-platform. Pins that the trait-less upstream path resolves the same
    /// legacy argv the meta-launcher path produces.</summary>
    [Fact]
    public async Task Golden_Vanilla_1_5_2_UpstreamShape_DeclaredMainClassLaunchesIdentically()
    {
        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.5.2").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.Minecraft")
            .WithAssetEntry(Assets("pre-1.6"))
            .WithMainJarUrl("https://example.invalid/1.5.2.jar")
            .WithLegacyArguments(
                "${auth_player_name} ${auth_session} --gameDir ${game_directory} --assetsDir ${game_assets}")
            .WithLibraries(
                Maven("org.lwjgl.lwjgl:lwjgl:2.9.0"),
                NativeOnly("org.lwjgl.lwjgl:lwjgl-platform:2.9.0"),
                Maven("net.java.jinput:jinput:2.0.5"))
            .Build();

        using var client = CreateClient(vanilla);
        var (profile, cmd) = await BuildAsync(client, "net.minecraft", "1.5.2", Session());

        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "lwjgl", "2.9.0", "lwjgl-2.9.0.jar"),
            Lib("net", "java", "jinput", "jinput", "2.0.5", "jinput-2.0.5.jar"),
            ClientJar("1.5.2"));

        // The declared MainClass wins over the trait fallback — and being declared, it is
        // identical to what the fallback would have chosen anyway.
        profile.MainClass.Should().Be("net.minecraft.client.Minecraft");
        profile.Traits.Should().BeEmpty("piston manifests carry no traits");

        cmd.Should().Be(Cmd([
            JavaPath,
            "-cp", classpath,
            .. NativesProps(),
            "net.minecraft.client.Minecraft",
            "Notch", "token:<access_token>:<uuid>",
            "--gameDir", GameDir,
            "--assetsDir", Path.Combine(GameDir, "resources"),
        ]));

        cmd.Should().NotContain("lwjgl-platform");
    }

    /// <summary>1.6.4 — the virtual asset layout, keyed by index id rather than by version so every
    /// version sharing an index shares one materialised tree. Also pins that <c>--session</c> and
    /// <c>--userProperties</c>, which are not part of the known-vanilla-flag vocabulary, survive
    /// legacy-argument processing as plain positional tokens in their original order.</summary>
    [Fact]
    public async Task Golden_Vanilla_1_6_4_UsesVirtualAssetTree_AndPassesUnknownLegacyFlagsThrough()
    {
        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.6.4").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.main.Main")
            .WithAssetEntry(Assets("legacy"))
            .WithMainJarUrl("https://example.invalid/1.6.4.jar")
            .WithLegacyArguments(
                "--username ${auth_player_name} --session ${auth_session} --version ${version_name} "
                + "--gameDir ${game_directory} --assetsDir ${game_assets} "
                + "--userProperties ${user_properties} --userType ${user_type}")
            .WithLibraries(Maven("org.lwjgl.lwjgl:lwjgl:2.9.1"))
            .Build();

        using var client = CreateClient(vanilla);
        var (_, cmd) = await BuildAsync(client, "net.minecraft", "1.6.4", Session());

        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "lwjgl", "2.9.1", "lwjgl-2.9.1.jar"),
            ClientJar("1.6.4"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-cp", classpath,
            .. NativesProps(),
            "net.minecraft.client.main.Main",
            "--username", "Notch",
            "--session", "token:<access_token>:<uuid>",
            "--version", "1.6.4",
            "--gameDir", GameDir,
            "--assetsDir", Path.Combine(AssetsDir, "virtual", "legacy"),
            "--userProperties", "{}",
            "--userType", "mojang",
        ]));
    }

    /// <summary>1.7.10 — the first version that reads the hash-based <c>objects/</c> tree directly,
    /// so <c>--assetsDir</c> points at the plain assets root and the manifest spells the placeholder
    /// <c>${assets_root}</c>.</summary>
    [Fact]
    public async Task Golden_Vanilla_1_7_10_UsesHashedAssetsRoot()
    {
        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.7.10").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.main.Main")
            .WithAssetEntry(Assets("1.7.10"))
            .WithMainJarUrl("https://example.invalid/1.7.10.jar")
            .WithLegacyArguments(
                "--username ${auth_player_name} --version ${version_name} --gameDir ${game_directory} "
                + "--assetsDir ${assets_root} --assetIndex ${assets_index_name} --uuid ${auth_uuid} "
                + "--accessToken ${auth_access_token} --userType ${user_type} --versionType ${version_type}")
            .WithLibraries(Maven("org.lwjgl.lwjgl:lwjgl:2.9.1"))
            .Build();

        using var client = CreateClient(vanilla);
        var (_, cmd) = await BuildAsync(client, "net.minecraft", "1.7.10", Session("msa"));

        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "lwjgl", "2.9.1", "lwjgl-2.9.1.jar"),
            ClientJar("1.7.10"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-cp", classpath,
            .. NativesProps(),
            "net.minecraft.client.main.Main",
            "--username", "Notch",
            "--version", "1.7.10",
            "--gameDir", GameDir,
            "--assetsDir", AssetsDir,
            "--assetIndex", "1.7.10",
            "--uuid", "<uuid>",
            "--accessToken", "<access_token>",
            "--userType", "msa",
            "--versionType", "release",
        ]));
    }

    /// <summary>1.12.2 + Forge — the LaunchWrapper tier, and the regression golden for
    /// cross-component legacy-argument merging. Both components declare a full legacy argument
    /// string; the documented contract is that the higher-order component's value wins and the flag
    /// appears exactly once. The bug this pins used to drop the overriding value entirely, because
    /// the flag→position map was shared across components while the token list was rebuilt per
    /// component.</summary>
    [Fact]
    public async Task Golden_LaunchWrapper_1_12_2_Forge_HigherOrderComponentOverridesLegacyFlag()
    {
        const string vanillaLegacy =
            "--username ${auth_player_name} --version ${version_name} --gameDir ${game_directory} "
            + "--assetsDir ${assets_root} --versionType ${version_type}";

        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.12.2").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.main.Main")
            .WithAssetEntry(Assets("1.12"))
            .WithMainJarUrl("https://example.invalid/1.12.2.jar")
            .WithLegacyArguments(vanillaLegacy)
            .WithLibraries(Maven("org.lwjgl.lwjgl:lwjgl:2.9.4-nightly-20150209"))
            .Build();

        var forge = new MetaComponentBuilder()
            .WithUid("net.minecraftforge").WithVersion("14.23.5.2859")
            .WithKind(ComponentKind.Loader).WithOrder(1)
            .WithRequires(new MetaRequirement { Uid = "net.minecraft", ExactVersion = "1.12.2" })
            .WithTier(LaunchTier.LaunchWrapper)
            .WithMainClass("net.minecraft.launchwrapper.Launch")
            // Same five flags, but --versionType carries a literal Forge value.
            .WithLegacyArguments(
                "--username ${auth_player_name} --version ${version_name} --gameDir ${game_directory} "
                + "--assetsDir ${assets_root} --versionType Forge")
            .WithTweakers("net.minecraftforge.fml.common.launcher.FMLTweaker")
            .WithLibraries(
                Maven("net.minecraft:launchwrapper:1.12"),
                Maven("net.minecraftforge:forge:1.12.2-14.23.5.2859:universal"))
            .Build();

        using var client = CreateClient(vanilla, forge);
        var (_, cmd) = await BuildAsync(client, "net.minecraftforge", "14.23.5.2859", Session(),
            mcVersion: "1.12.2");

        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "lwjgl", "2.9.4-nightly-20150209",
                "lwjgl-2.9.4-nightly-20150209.jar"),
            Lib("net", "minecraft", "launchwrapper", "1.12", "launchwrapper-1.12.jar"),
            Lib("net", "minecraftforge", "forge", "1.12.2-14.23.5.2859",
                "forge-1.12.2-14.23.5.2859-universal.jar"),
            ClientJar("1.12.2"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-cp", classpath,
            .. NativesProps(),
            "net.minecraft.launchwrapper.Launch",
            "--username", "Notch",
            "--version", "1.12.2",
            "--gameDir", GameDir,
            "--assetsDir", AssetsDir,
            "--versionType", "Forge",
            "--tweakClass", "net.minecraftforge.fml.common.launcher.FMLTweaker",
        ]));

        cmd.Split(' ').Count(t => t == "--versionType").Should().Be(1,
            "a flag declared by two components must be merged, not duplicated");
        cmd.Should().NotContain("--versionType release",
            "the higher-order component's value wins");
    }

    /// <summary>1.16.5 — structured (ruled) arguments rather than a legacy string. Pins rule
    /// evaluation on three axes at once: feature-gated game args are dropped when the feature is
    /// absent, OS-gated JVM args and libraries are dropped on a non-matching platform, and a
    /// library whose rules are <c>[allow, disallow osx]</c> survives on linux because the last
    /// <em>matching</em> rule wins. Also covers trait application, explicit launcher identity, and
    /// every LaunchOptions knob that reaches the argv.</summary>
    [Fact]
    public async Task Golden_Vanilla_1_16_5_FiltersByRules_AppliesTraitsAndOptions()
    {
        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.16.5").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.main.Main")
            .WithTraits("IntelGraphicsFix")
            .WithAssetEntry(Assets("1.16"))
            .WithMainJarUrl("https://example.invalid/1.16.5.jar")
            .WithJvmArguments("-Dminecraft.launcher.brand=${launcher_name}")
            .WithJvmArguments("-Dminecraft.launcher.version=${launcher_version}")
            .WithRuledJvmArgument(new RuledArgument
            {
                Values = ["-XstartOnFirstThread"],
                Rules = [new LaunchRule { Action = "allow", OsName = "osx" }],
            })
            .WithGameArguments("--username", "${auth_player_name}")
            .WithGameArguments("--version", "${version_name}")
            .WithGameArguments("--gameDir", "${game_directory}")
            .WithGameArguments("--assetsDir", "${assets_root}")
            .WithGameArguments("--assetIndex", "${assets_index_name}")
            .WithGameArguments("--uuid", "${auth_uuid}")
            .WithGameArguments("--accessToken", "${auth_access_token}")
            .WithGameArguments("--userType", "${user_type}")
            .WithRuledGameArgument(new RuledArgument
            {
                Values = ["--demo"],
                Rules =
                [
                    new LaunchRule
                    {
                        Action = "allow",
                        Features = new Dictionary<string, bool> { ["is_demo_user"] = true },
                    },
                ],
            })
            .WithRuledGameArgument(new RuledArgument
            {
                Values = ["--width", "${resolution_width}", "--height", "${resolution_height}"],
                Rules =
                [
                    new LaunchRule
                    {
                        Action = "allow",
                        Features = new Dictionary<string, bool> { ["has_custom_resolution"] = true },
                    },
                ],
            })
            .WithLibraries(
                Direct("org.lwjgl:lwjgl:3.2.2"),
                NativeOnly("org.lwjgl:lwjgl:3.2.2:natives-linux"),
                new LibraryEntry
                {
                    Name = "com.mojang:text2speech:1.11.3",
                    Url = "https://example.invalid/text2speech.jar",
                    Rules =
                    [
                        new LaunchRule { Action = "allow" },
                        new LaunchRule { Action = "disallow", OsName = "osx" },
                    ],
                },
                new LibraryEntry
                {
                    Name = "ca.weblite:java-objc-bridge:1.0.0",
                    Url = "https://example.invalid/objc.jar",
                    Rules = [new LaunchRule { Action = "allow", OsName = "osx" }],
                })
            .Build();

        var options = new LaunchOptions
        {
            MaxMemory = "4G",
            InitialMemory = "512M",
            WindowWidth = 1280,
            WindowHeight = 720,
            ServerAddress = "mc.example.com",
            ServerPort = 25566,
        };

        using var client = CreateClient(vanilla);
        var (_, cmd) = await BuildAsync(client, "net.minecraft", "1.16.5", Session("msa"), options,
            new LauncherPlaceholders { Name = "ReLauncher", Version = "2.0.0" });

        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "3.2.2", "lwjgl-3.2.2.jar"),
            Lib("com", "mojang", "text2speech", "1.11.3", "text2speech-1.11.3.jar"),
            ClientJar("1.16.5"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-cp", classpath,
            "-Dminecraft.launcher.brand=ReLauncher",
            "-Dminecraft.launcher.version=2.0.0",
            .. NativesProps(),
            "-Dorg.lwjgl.opengl.Display.enableHighDPI=true",
            "-Xmx4G",
            "-Xms512M",
            "net.minecraft.client.main.Main",
            "--username", "Notch",
            "--version", "1.16.5",
            "--gameDir", GameDir,
            "--assetsDir", AssetsDir,
            "--assetIndex", "1.16",
            "--uuid", "<uuid>",
            "--accessToken", "<access_token>",
            "--userType", "msa",
            "--width", "1280",
            "--height", "720",
            "--server", "mc.example.com",
            "--port", "25566",
        ]));

        cmd.Should().NotContain("java-objc-bridge", "an osx-only library must not reach a linux classpath");
        cmd.Should().Contain("text2speech", "rules [allow, disallow osx] resolve to allowed on linux");
        cmd.Should().NotContain("--demo", "the is_demo_user feature is absent");
    }

    /// <summary>1.20.1 + Forge — the ModLauncher tier. Pins the module path preceding the classpath,
    /// the installer JAR path resolved out of the profile's installer libraries for ForgeWrapper,
    /// and <c>--launchTarget</c> landing after the vanilla game arguments.</summary>
    [Fact]
    public async Task Golden_ModLauncher_1_20_1_Forge_EmitsModulePathAndInstallerPath()
    {
        var bootstrap = Direct("cpw.mods:bootstraplauncher:1.1.2");
        var securejar = Direct("cpw.mods:securejarhandler:2.1.10");
        var asm = Direct("org.ow2.asm:asm:9.5");

        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.20.1").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.main.Main")
            .WithAssetEntry(Assets("5"))
            .WithMainJarUrl("https://example.invalid/1.20.1.jar")
            .WithGameArguments("--username", "${auth_player_name}")
            .WithGameArguments("--gameDir", "${game_directory}")
            .WithGameArguments("--assetsDir", "${assets_root}")
            .WithGameArguments("--assetIndex", "${assets_index_name}")
            .WithLibraries(Direct("org.lwjgl:lwjgl:3.3.1"), NativeOnly("org.lwjgl:lwjgl:3.3.1:natives-linux"))
            .Build();

        var forge = new MetaComponentBuilder()
            .WithUid("net.minecraftforge").WithVersion("47.1.0")
            .WithKind(ComponentKind.Loader).WithOrder(1)
            .WithRequires(new MetaRequirement { Uid = "net.minecraft", ExactVersion = "1.20.1" })
            .WithTier(LaunchTier.ModLauncher)
            .WithMainClass("cpw.mods.bootstraplauncher.BootstrapLauncher")
            .WithJvmArguments("-Dforgewrapper.installer=${forge_installer_path}")
            .WithLaunchTarget("forgeclient")
            .WithLibraries(bootstrap, securejar, asm, Maven("net.minecraftforge:forge:1.20.1-47.1.0:universal"))
            .WithModuleLibraries(bootstrap, securejar, asm)
            .WithInstallerLibraries(Maven("net.minecraftforge:forge:1.20.1-47.1.0:installer"))
            .Build();

        using var client = CreateClient(vanilla, forge);
        var (_, cmd) = await BuildAsync(client, "net.minecraftforge", "47.1.0", Session(), mcVersion: "1.20.1");

        var bootstrapPath = Lib("cpw", "mods", "bootstraplauncher", "1.1.2", "bootstraplauncher-1.1.2.jar");
        var securejarPath = Lib("cpw", "mods", "securejarhandler", "2.1.10", "securejarhandler-2.1.10.jar");
        var asmPath = Lib("org", "ow2", "asm", "asm", "9.5", "asm-9.5.jar");
        var installerPath = Lib("net", "minecraftforge", "forge", "1.20.1-47.1.0",
            "forge-1.20.1-47.1.0-installer.jar");

        var modulePath = Cp(bootstrapPath, securejarPath, asmPath);
        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "3.3.1", "lwjgl-3.3.1.jar"),
            bootstrapPath,
            securejarPath,
            asmPath,
            Lib("net", "minecraftforge", "forge", "1.20.1-47.1.0", "forge-1.20.1-47.1.0-universal.jar"),
            ClientJar("1.20.1"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-p", modulePath,
            "-cp", classpath,
            $"-Dforgewrapper.installer={installerPath}",
            .. NativesProps(),
            "cpw.mods.bootstraplauncher.BootstrapLauncher",
            "--username", "Notch",
            "--gameDir", GameDir,
            "--assetsDir", AssetsDir,
            "--assetIndex", "5",
            "--launchTarget", "forgeclient",
        ]));
    }

    /// <summary>1.21.1 + NeoForge — the late-bound classpath placeholder inside a compound token.
    /// <c>${classpath}</c> is deliberately absent from the placeholder table because it is only
    /// known after the tier has assembled the classpath, so it is substituted in a separate pass
    /// that has to handle a placeholder embedded in a larger argument, not just a whole token.</summary>
    [Fact]
    public async Task Golden_ModLauncher_1_21_1_NeoForge_SubstitutesClasspathInsideCompoundToken()
    {
        var bootstrap = Direct("cpw.mods:bootstraplauncher:1.1.2");

        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.21.1").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.main.Main")
            .WithAssetEntry(Assets("17"))
            .WithMainJarUrl("https://example.invalid/1.21.1.jar")
            .WithGameArguments("--username", "${auth_player_name}")
            .WithLibraries(Direct("org.lwjgl:lwjgl:3.3.3"))
            .Build();

        var neoforge = new MetaComponentBuilder()
            .WithUid("net.neoforged").WithVersion("21.1.57")
            .WithKind(ComponentKind.Loader).WithOrder(1)
            .WithRequires(new MetaRequirement { Uid = "net.minecraft", ExactVersion = "1.21.1" })
            .WithTier(LaunchTier.ModLauncher)
            .WithMainClass("cpw.mods.bootstraplauncher.BootstrapLauncher")
            .WithJvmArguments("-DlegacyClassPath=${classpath}")
            .WithLaunchTarget("neoforgeclient")
            .WithLibraries(bootstrap)
            .WithModuleLibraries(bootstrap)
            .Build();

        using var client = CreateClient(vanilla, neoforge);
        var (_, cmd) = await BuildAsync(client, "net.neoforged", "21.1.57", Session(), mcVersion: "1.21.1");

        var bootstrapPath = Lib("cpw", "mods", "bootstraplauncher", "1.1.2", "bootstraplauncher-1.1.2.jar");
        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "3.3.3", "lwjgl-3.3.3.jar"),
            bootstrapPath,
            ClientJar("1.21.1"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-p", bootstrapPath,
            "-cp", classpath,
            $"-DlegacyClassPath={classpath}",
            .. NativesProps(),
            "cpw.mods.bootstraplauncher.BootstrapLauncher",
            "--username", "Notch",
            "--launchTarget", "neoforgeclient",
        ]));
    }

    /// <summary>A ModLauncher profile that declares <c>${module_path}</c> but no module libraries.
    /// The token must be dropped rather than emitted as an empty argument: <c>-p ""</c> makes the
    /// JVM refuse to start, and a bare empty argv slot is worse than a missing one.</summary>
    [Fact]
    public async Task Golden_ModLauncher_WholeTokenModulePath_IsDroppedWhenThereIsNoModulePath()
    {
        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.20.4").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("cpw.mods.bootstraplauncher.BootstrapLauncher")
            .WithTier(LaunchTier.ModLauncher)
            .WithAssetEntry(Assets("12"))
            .WithMainJarUrl("https://example.invalid/1.20.4.jar")
            .WithJvmArguments("${module_path}")
            .WithJvmArguments("-Dfoo=bar")
            .WithLibraries(Direct("org.lwjgl:lwjgl:3.3.3"))
            .Build();

        using var client = CreateClient(vanilla);
        var (_, cmd) = await BuildAsync(client, "net.minecraft", "1.20.4", Session());

        var classpath = Cp(
            Lib("org", "lwjgl", "lwjgl", "3.3.3", "lwjgl-3.3.3.jar"),
            ClientJar("1.20.4"));

        cmd.Should().Be(Cmd([
            JavaPath,
            "-cp", classpath,
            "-Dfoo=bar",
            .. NativesProps(),
            "cpw.mods.bootstraplauncher.BootstrapLauncher",
        ]));

        cmd.Should().NotContain("${module_path}");
        cmd.Should().NotContain("-p ", "there are no module libraries, so no -p may be emitted");
    }

    /// <summary>Every 1.13+ version manifest declares
    /// <c>-Dminecraft.launcher.brand=${launcher_name}</c>. A host that does not set its own identity
    /// must still get a resolved value: an unresolved placeholder reaches the JVM as the literal
    /// text <c>${launcher_name}</c> and is reported to Mojang's session service as the brand.</summary>
    [Fact]
    public async Task LauncherIdentity_WithNoHostIdentitySet_StillResolvesToConcreteValues()
    {
        var vanilla = new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("1.20.1").WithKind(ComponentKind.Game).WithOrder(0)
            .WithMainClass("net.minecraft.client.main.Main")
            .WithAssetEntry(Assets("5"))
            .WithJvmArguments("-Dminecraft.launcher.brand=${launcher_name}")
            .WithJvmArguments("-Dminecraft.launcher.version=${launcher_version}")
            .Build();

        using var client = CreateClient(vanilla);
        // No LauncherPlaceholders passed — this is the default-context path.
        var (_, cmd) = await BuildAsync(client, "net.minecraft", "1.20.1", Session());

        cmd.Should().NotContain("${launcher_name}");
        cmd.Should().NotContain("${launcher_version}");
        cmd.Should().Contain("-Dminecraft.launcher.brand=ReLib");
        cmd.Should().MatchRegex(@"-Dminecraft\.launcher\.version=\d+\.\d+");
    }
}
