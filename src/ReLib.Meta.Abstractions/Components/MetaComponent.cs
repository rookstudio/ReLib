using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Meta.Abstractions.Components;

/// <summary>Canonical metadata component — the core abstraction.</summary>
public sealed record MetaComponent
{
    /// <summary>Unique component identifier (e.g. "net.minecraft", "net.minecraftforge").</summary>
    public required string Uid { get; init; }

    /// <summary>Component version (e.g. "1.20.4", "47.3.0").</summary>
    public required string Version { get; init; }

    /// <summary>Component kind.</summary>
    public required ComponentKind Kind { get; init; }

    /// <summary>Display name (e.g. "Minecraft", "Forge").</summary>
    public required string Name { get; init; }

    /// <summary>Schema format version.</summary>
    public SchemaVersion FormatVersion { get; init; } = 1;

    /// <summary>Merge order (lower = earlier). Observed: vanilla -2, Forge 5, Fabric/Quilt 10.</summary>
    public int Order { get; init; }

    /// <summary>Dependencies on other components.</summary>
    public IReadOnlyList<MetaRequirement> Requires { get; init; } = [];

    /// <summary>Recommended dependencies.</summary>
    public IReadOnlyList<MetaRequirement> Recommends { get; init; } = [];

    /// <summary>Auto-resolve these additional components (e.g. LWJGL from meta-launcher). Source sets them.</summary>
    public IReadOnlyList<MetaComponentRef> AutoResolve { get; init; } = [];

    /// <summary>meta-launcher +traits (only on net.minecraft). FirstThreadOnMacOS, XR:Initial, etc.</summary>
    public IReadOnlyList<string> Traits { get; init; } = [];

    /// <summary>Java version requirement (only on net.minecraft).</summary>
    public JavaRequirement? JavaRequirement { get; init; }

    /// <summary>Asset index (only on net.minecraft).</summary>
    public AssetEntry? AssetIndex { get; init; }

    /// <summary>URL to download the main client JAR (from mainJar.downloads.artifact.url).</summary>
    public string? MainJarUrl { get; init; }

    /// <summary>SHA-1 of the main client JAR (from mainJar.downloads.artifact.sha1). Null when the
    /// source publishes no digest, in which case the download cannot be verified.</summary>
    public string? MainJarSha1 { get; init; }

    /// <summary>Byte size of the main client JAR, for download progress accounting.</summary>
    public long? MainJarSize { get; init; }

    /// <summary>Launch fragment — what this component contributes to the merged launch profile.</summary>
    public LaunchFragment? Fragment { get; init; }

    /// <summary>Release timestamp string.</summary>
    public string? ReleaseTime { get; init; }

    /// <summary>Release type: "release" | "snapshot" | "old_alpha" | "old_beta".</summary>
    public string? ReleaseType { get; init; }
}
