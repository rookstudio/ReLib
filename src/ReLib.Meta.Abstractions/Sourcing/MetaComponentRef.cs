namespace ReLib.Meta.Abstractions.Sourcing;

/// <summary>Reference to a component in a source index.</summary>
public sealed record MetaComponentRef
{
    /// <summary>Unique component identifier.</summary>
    public required string Uid { get; init; }

    /// <summary>Component version.</summary>
    public required string Version { get; init; }

    /// <summary>Display name.</summary>
    public string? Name { get; init; }

    /// <summary>Component kind.</summary>
    public ComponentKind Kind { get; init; }

    /// <summary>Release type string from index.</summary>
    public string? ReleaseType { get; init; }

    /// <summary>Release timestamp string.</summary>
    public string? ReleaseTime { get; init; }

    /// <summary>Whether this version is recommended.</summary>
    public bool Recommended { get; init; }

    /// <summary>Target Minecraft version a loader component is built for, from the index entry's
    /// <c>net.minecraft</c> requirement (<c>equals</c> or <c>suggests</c>). Null when the entry
    /// declares no Minecraft constraint (e.g. Fabric/Quilt, which support any version).</summary>
    public string? McVersion { get; init; }

    /// <summary>Compatible Minecraft version range from the index entry's <c>net.minecraft</c>
    /// requirement (<c>compatible</c>), e.g. <c>"[1.20,1.20.4]"</c>. Null when not constrained.</summary>
    public string? McVersionRange { get; init; }

    /// <summary>SHA-256 hash of the version JSON.</summary>
    public string? Sha256 { get; init; }
}
