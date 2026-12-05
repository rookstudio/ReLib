namespace ReLib.Mods.Metadata;

/// <summary>
/// Lightweight mod metadata extracted from a JAR file by reading
/// loader-specific metadata files (fabric.mod.json, META-INF/mods.toml, etc.).
/// </summary>
public sealed record JarMetadata(
    string Name,
    string? Version,
    string? Description,
    IReadOnlyList<string>? Authors
);
