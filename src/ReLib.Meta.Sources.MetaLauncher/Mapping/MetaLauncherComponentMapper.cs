namespace ReLib.Meta.Sources.MetaLauncher.Mapping;

using Json;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Libraries;

/// <summary>Maps meta-launcher version JSON to Abstractions MetaComponent.</summary>
internal static class MetaLauncherComponentMapper
{
    public static MetaComponent MapToComponent(MetaLauncherVersionJson json, ComponentKind? kind = null)
    {
        var resolvedKind = kind ?? DetermineKind(json);
        var fragment = MapFragment(json);

        JavaRequirement? javaReq = null;
        if (json.CompatibleJavaMajors != null || json.CompatibleJavaName != null)
        {
            javaReq = new JavaRequirement
            {
                MajorVersions = json.CompatibleJavaMajors?.AsReadOnly() ?? [],
                ComponentName = json.CompatibleJavaName,
            };
        }

        AssetEntry? asset = null;
        if (json.AssetIndex != null)
        {
            asset = new AssetEntry
            {
                Id = json.AssetIndex.Id ?? "",
                Sha1 = json.AssetIndex.Sha1 ?? "",
                Size = json.AssetIndex.Size ?? 0,
                TotalSize = json.AssetIndex.TotalSize ?? 0,
                Url = json.AssetIndex.Url ?? "",
            };
        }

        // LWJGL is a separate meta-launcher component that net.minecraft's own `requires` already points at
        // (e.g. 1.20.1 suggests org.lwjgl3 3.3.1, 1.17.1 → 3.2.2). The dependency resolver follows
        // that, so we must NOT also force a version here: hardcoding 3.4.1 put a second lwjgl-core
        // jar on the classpath alongside the version MC ships, and glfw failed with NoSuchMethodError
        // (apiGetFunctionAddressOptional) because the wrong core shadowed it.
        return new MetaComponent
        {
            Uid = json.Uid ?? "",
            Version = json.Version ?? "",
            Name = json.Name ?? "",
            Kind = resolvedKind,
            FormatVersion = json.FormatVersion,
            Order = json.Order ?? 10,
            Requires = MapRequirements(json.Requires).AsReadOnly(),
            Recommends = MapRequirements(json.Recommends).AsReadOnly(),
            Traits = (json.Traits ?? []).AsReadOnly(),
            JavaRequirement = javaReq,
            AssetIndex = asset,
            MainJarUrl = json.MainJar?.Downloads?.Artifact?.Url,
            MainJarSha1 = json.MainJar?.Downloads?.Artifact?.Sha1,
            MainJarSize = json.MainJar?.Downloads?.Artifact?.Size,
            Fragment = fragment,
            ReleaseTime = json.ReleaseTime,
            ReleaseType = json.Type,
        };
    }

    public static List<MetaRequirement> MapRequirements(List<MetaLauncherRequirementJson>? reqs)
    {
        if (reqs == null) return [];

        return reqs.Select(r => new MetaRequirement
        {
            Uid = r.Uid ?? "",
            ExactVersion = r.ExactVersion,
            Suggests = r.Suggests,
            Compatible = r.Compatible,
            Recommends = r.Recommends,
        }).ToList();
    }

    public static ComponentKind DetermineKind(MetaLauncherVersionJson json) => DetermineKind(json.Uid ?? "");

    /// <summary>Kind of a component by uid alone — used when only the index is available.</summary>
    public static ComponentKind DetermineKind(string uid) => uid switch
    {
        WellKnownUids.Minecraft => ComponentKind.Game,
        "net.minecraftforge" => ComponentKind.Loader,
        "net.neoforged" => ComponentKind.Loader,
        "net.fabricmc.fabric-loader" => ComponentKind.Loader,
        "org.quiltmc.quilt-loader" => ComponentKind.Loader,
        "com.mumfrey.liteloader" => ComponentKind.Loader,
        "com.azul.java" => ComponentKind.JavaRuntime,
        "net.adoptium.java" => ComponentKind.JavaRuntime,
        "net.minecraft.java" => ComponentKind.JavaRuntime,
        _ => ComponentKind.Patch,
    };

    private static LaunchFragment MapFragment(MetaLauncherVersionJson json)
    {
        // meta-launcher `libraries` are the launch classpath. `mavenFiles` are auxiliary artifacts a
        // loader needs on disk but NOT on the classpath — for Forge/NeoForge this is the installer
        // processor toolchain (installer JAR, binarypatcher, installertools, jarsplitter,
        // ForgeAutoRenamingTool, mcp_config, and their deps). ForgeWrapper runs the installer from
        // these at launch time. Keeping them off -cp is what the ModLauncher tier relies on.
        var libraries = MapLibraries(json.Libraries);
        var installerLibraries = MapLibraries(json.MavenFiles);

        var mainClass = json.MainClass;
        var tweakers = json.Tweakers ?? [];
        var tier = DetermineTier(mainClass, tweakers);

        // Build JVM arguments from the JSON metadata, then inject tier-specific flags.
        var jvmArgs = MapRuledArguments(json.Arguments?.Jvm);
        if (tier == LaunchTier.ModLauncher)
            InjectModLauncherArgs(jvmArgs);

        return new LaunchFragment
        {
            MainClass = mainClass,
            Tier = tier,
            LegacyArguments = json.MinecraftArguments,
            GameArguments = MapRuledArguments(json.Arguments?.Game).AsReadOnly(),
            JvmArguments = jvmArgs.AsReadOnly(),
            Libraries = libraries.AsReadOnly(),
            InstallerLibraries = installerLibraries.AsReadOnly(),
            Tweakers = tweakers.AsReadOnly(),
            Agents = json.Agents?.AsReadOnly() ?? [],
        };
    }

    /// <summary>Inject ModLauncher (Forge/NeoForge) JVM flags into the argument list.
    /// These were historically hardcoded in the engine's tier strategy; now they are contributed
    /// by the metadata source so the engine stays loader-agnostic.
    ///
    /// Dynamic paths use <c>${placeholders}</c> that the engine's <c>PlaceholderResolver</c>
    /// expands at launch time:
    /// <list type="bullet">
    ///   <item><c>${client_jar_path}</c> and <c>${library_directory}</c> are standard placeholders
    ///   already provided by the engine.</item>
    ///   <item><c>${forge_installer_path}</c> is resolved from <c>InstallerLibraries</c> at
    ///   launch time by the engine's context builder.</item>
    /// </list></summary>
    private static void InjectModLauncherArgs(List<RuledArgument> jvmArgs)
    {
        // --add-opens flags required by Forge/NeoForge module system.
        // These are unconditional — every ModLauncher loader needs them.
        var addOpens = new[]
        {
            "--add-opens=java.base/java.lang=ALL-UNNAMED",
            "--add-opens=java.base/java.util=ALL-UNNAMED",
            "--add-opens=java.base/java.lang.reflect=ALL-UNNAMED",
            "--add-opens=java.base/java.text=ALL-UNNAMED",
            "--add-opens=java.desktop/java.awt=ALL-UNNAMED",
        };
        foreach (var flag in addOpens)
            jvmArgs.Add(new RuledArgument { Values = [flag] });

        // ForgeWrapper system properties. Paths use placeholders resolved at launch time.
        jvmArgs.Add(new RuledArgument { Values = ["-Dforgewrapper.installer=${forge_installer_path}"] });
        jvmArgs.Add(new RuledArgument { Values = ["-Dforgewrapper.minecraft=${client_jar_path}"] });
        jvmArgs.Add(new RuledArgument { Values = ["-Dforgewrapper.librariesDir=${library_directory}"] });
    }

    private static List<LibraryEntry> MapLibraries(List<MetaLauncherLibraryJson>? entries)
    {
        if (entries == null) return [];
        var result = new List<LibraryEntry>();
        foreach (var lib in entries)
        {
            if (lib.Name == null) continue;

            // Do not collapse duplicate names here. Meta-launcher publishes LWJGL 3.1.x-3.2.x
            // as two entries with the same coordinate: the classpath jar and a second entry
            // carrying `natives` + `downloads.classifiers`. The classpath/native key split in
            // LibraryDeduplicator is what keeps both; dropping one before it sees them removed
            // every native for 1.13-1.18.2.
            result.Add(MetaLauncherLibraryUrlResolver.Resolve(lib));
        }
        return result;
    }

    /// <summary>Map meta-launcher argument entries to RuledArgument, preserving any OS/feature rules.</summary>
    private static List<RuledArgument> MapRuledArguments(List<MetaLauncherArgumentJson>? entries)
    {
        if (entries == null) return [];
        return entries.Select(MapRuledArgument).ToList();
    }

    private static RuledArgument MapRuledArgument(MetaLauncherArgumentJson arg)
    {
        var rules = arg.Rules?.Select(MetaLauncherLibraryUrlResolver.MapRule).ToList().AsReadOnly() ?? [];
        return new RuledArgument
        {
            Values = arg.Values.AsReadOnly(),
            Rules = rules,
        };
    }

    /// <summary>Classify how a component expects to be launched. Only components that carry a
    /// launch mechanism return a tier; a pure patch (no main class, no tweakers) returns null so
    /// it does not override the tier chosen by the game/loader in the merged profile.</summary>
    private static LaunchTier? DetermineTier(string? mainClass, List<string> tweakers)
    {
        // ModLauncher/BootstrapLauncher (modern Forge 1.17+, NeoForge). meta-launcher drives this through
        // ForgeWrapper, which runs the installer and sets up the module layer in-process — so we
        // keep ForgeWrapper as the main class rather than rewriting it to cpw.mods.modlauncher.
        if (mainClass?.Contains("forgewrapper", StringComparison.OrdinalIgnoreCase) == true)
            return LaunchTier.ModLauncher;

        // LaunchWrapper era (legacy Forge/LiteLoader): net.minecraft.launchwrapper.Launch driven
        // by --tweakClass arguments.
        if (mainClass?.Contains("launchwrapper", StringComparison.OrdinalIgnoreCase) == true
            || tweakers.Count > 0)
            return LaunchTier.LaunchWrapper;

        // Plain classpath launch: vanilla Minecraft and knot-launcher loaders (Fabric, Quilt).
        if (mainClass != null)
            return LaunchTier.Vanilla;

        return null;
    }
}
