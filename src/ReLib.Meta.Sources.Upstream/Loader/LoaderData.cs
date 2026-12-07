using ReLib.Meta.Abstractions.Components;

namespace ReLib.Meta.Sources.Upstream.Loader;

/// <summary>Which versions should be flagged <see cref="ReLib.Meta.Abstractions.Sourcing.MetaComponentRef.Recommended"/>
/// in the index. Knot loaders differ: Quilt recommends any stable loader, Fabric additionally
/// skips loaders for pre-release game versions.</summary>
public enum RecommendedRule
{
    /// <summary>Recommend stable loaders regardless of game version (Quilt).</summary>
    StableOnly,

    /// <summary>Recommend stable loaders on stable game versions (Fabric).</summary>
    StableAndNonPre,
}

/// <summary>
/// Everything that distinguishes one loader source from another — pure data, no behavior.
///
/// A loader is either a <em>knot</em> loader (Fabric, Quilt: game-versions index plus
/// Mojang-format profile JSON per loader) or a <em>maven</em> loader (Forge, NeoForge:
/// Maven metadata index plus the installer JAR that embeds the profile JSON).
/// Adding a new loader means adding one <see cref="LoaderData"/> — never a new source class.
/// </summary>
public sealed record LoaderData
{
    /// <summary>Component UID (e.g. "net.fabricmc.fabric-loader").</summary>
    public required string Uid { get; init; }

    /// <summary>Display-name template; <c>{0}</c> is replaced with the loader version.</summary>
    public required string NameFormat { get; init; }

    /// <summary>Merge order (loaders 5–10; the game is -2).</summary>
    public int Order { get; init; } = 10;

    /// <summary>Component kind (Loader for all current entries).</summary>
    public ComponentKind Kind { get; init; } = ComponentKind.Loader;

    // ── Knot shape (Fabric, Quilt) ──────────────────────────────────────────────

    /// <summary>URL returning the list of game versions with loader support.</summary>
    public string? GameVersionsUrl { get; init; }

    /// <summary>URL template for the loader list of one game version (<c>{0}</c> = game version).</summary>
    public string? LoadersUrlFormat { get; init; }

    /// <summary>URL template for the profile JSON (<c>{0}</c> = game version, <c>{1}</c> = loader version).</summary>
    public string? ProfileUrlFormat { get; init; }

    /// <summary>Prefix of the composite profile id (<c>fabric-loader-</c>, <c>quilt-loader-</c>).</summary>
    public string? ProfileIdPrefix { get; init; }

    /// <summary>Which index entries count as recommended.</summary>
    public RecommendedRule Recommended { get; init; } = RecommendedRule.StableOnly;

    // ── Maven shape (Forge, NeoForge) ───────────────────────────────────────────

    /// <summary>URL of the Maven metadata XML listing all versions.</summary>
    public string? MavenMetadataUrl { get; init; }

    /// <summary>Build the installer JAR URL for a version.</summary>
    public Func<string, string>? InstallerJarUrl { get; init; }

    /// <summary>Build the Maven coordinate the installer JAR lands at (classifier <c>installer</c>).</summary>
    public Func<string, string>? InstallerCoordinate { get; init; }

    /// <summary>Build the URL of the installer JAR's published SHA-1 sidecar. When set, the
    /// metadata source requires a well-formed digest so the installer that will execute
    /// processors is downloaded through the verified install pipeline.</summary>
    public Func<string, string>? InstallerJarSha1Url { get; init; }

    /// <summary>Extract the display number from a version (Forge: "47.4.10" out of
    /// "1.20.1-47.4.10"; NeoForge: the version itself).</summary>
    public Func<string, string>? DisplayVersion { get; init; }

    /// <summary>True when this loader uses the Maven shape.</summary>
    public bool IsMavenShape => MavenMetadataUrl != null;

    // ── Loader catalog ──────────────────────────────────────────────────────────

    /// <summary>Fabric knot loader data.</summary>
    /// <param name="host">Fabric meta API base URL.</param>
    public static LoaderData Fabric(string host = "https://meta.fabricmc.net") => new()
    {
        Uid = "net.fabricmc.fabric-loader",
        NameFormat = "Fabric Loader {0}",
        GameVersionsUrl = $"{host}/v2/versions/game",
        LoadersUrlFormat = $"{host}/v2/versions/loader/{{0}}",
        ProfileUrlFormat = $"{host}/v2/versions/loader/{{0}}/{{1}}/profile/json",
        ProfileIdPrefix = "fabric-loader-",
        Recommended = RecommendedRule.StableAndNonPre,
    };

    /// <summary>Quilt knot loader data.</summary>
    /// <param name="host">Quilt meta API base URL.</param>
    public static LoaderData Quilt(string host = "https://meta.quiltmc.org") => new()
    {
        Uid = "org.quiltmc.quilt-loader",
        NameFormat = "Quilt Loader {0}",
        GameVersionsUrl = $"{host}/v3/versions/game",
        LoadersUrlFormat = $"{host}/v3/versions/loader/{{0}}",
        ProfileUrlFormat = $"{host}/v3/versions/loader/{{0}}/{{1}}/profile/json",
        ProfileIdPrefix = "quilt-loader-",
    };

    /// <summary>Forge maven loader data.</summary>
    /// <param name="host">Forge maven repository base URL.</param>
    public static LoaderData Forge(string host = "https://maven.minecraftforge.net") => new()
    {
        Uid = "net.minecraftforge",
        NameFormat = "Forge {0}",
        MavenMetadataUrl = $"{host}/net/minecraftforge/forge/maven-metadata.xml",
        InstallerJarUrl = version => $"{host}/net/minecraftforge/forge/{version}/forge-{version}-installer.jar",
        InstallerCoordinate = version => $"net.minecraftforge:forge:{version}:installer",
        InstallerJarSha1Url = version => $"{host}/net/minecraftforge/forge/{version}/forge-{version}-installer.jar.sha1",
        DisplayVersion = ExtractForgeNumber,
    };

    /// <summary>NeoForge maven loader data.</summary>
    /// <param name="host">NeoForge maven repository base URL.</param>
    public static LoaderData NeoForge(string host = "https://maven.neoforged.net/releases") => new()
    {
        Uid = "net.neoforged",
        NameFormat = "NeoForge {0}",
        MavenMetadataUrl = $"{host}/net/neoforged/neoforge/maven-metadata.xml",
        InstallerJarUrl = version => $"{host}/net/neoforged/neoforge/{version}/neoforge-{version}-installer.jar",
        InstallerCoordinate = version => $"net.neoforged:neoforge:{version}:installer",
        InstallerJarSha1Url = version => $"{host}/net/neoforged/neoforge/{version}/neoforge-{version}-installer.jar.sha1",
        DisplayVersion = static version => version,
    };

    /// <summary>
    /// Extract the Forge version number from a combined version string.
    /// Format: <c>{mcVersion}-{forgeVersion}</c> (e.g. "1.20.1-47.4.10" → "47.4.10").
    /// </summary>
    internal static string ExtractForgeNumber(string forgeVersion)
    {
        var lastHyphen = forgeVersion.LastIndexOf('-');
        if (lastHyphen > 0)
        {
            var potential = forgeVersion[(lastHyphen + 1)..];
            if (potential.All(c => char.IsDigit(c) || c == '.'))
                return potential;
        }
        return forgeVersion;
    }
}
