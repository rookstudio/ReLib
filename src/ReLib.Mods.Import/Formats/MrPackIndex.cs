using System.Text.Json.Serialization;

namespace ReLib.Mods.Import.Formats;

/// <summary>Modrinth modpack index format (<c>modrinth.index.json</c> inside .mrpack ZIP).
/// See https://docs.modrinth.com/docs/modpacks/format_definition/</summary>
internal sealed record MrPackIndex
{
    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; init; }

    [JsonPropertyName("game")]
    public string? Game { get; init; }

    [JsonPropertyName("versionId")]
    public string? VersionId { get; init; }

    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("summary")]
    public string? Summary { get; init; }

    [JsonPropertyName("files")]
    public IReadOnlyList<MrPackFile>? Files { get; init; }

    [JsonPropertyName("dependencies")]
    public MrPackDependencies? Dependencies { get; init; }
}

internal sealed record MrPackFile
{
    [JsonPropertyName("path")]
    public string? Path { get; init; }

    [JsonPropertyName("hashes")]
    public MrPackHashes? Hashes { get; init; }

    [JsonPropertyName("downloads")]
    public IReadOnlyList<string>? Downloads { get; init; }

    [JsonPropertyName("fileSize")]
    public long FileSize { get; init; }

    [JsonPropertyName("env")]
    public MrPackEnvironment? Environment { get; init; }
}

internal sealed record MrPackEnvironment
{
    [JsonPropertyName("client")]
    public string Client { get; init; } = "required";

    [JsonPropertyName("server")]
    public string Server { get; init; } = "required";
}

internal sealed record MrPackHashes
{
    [JsonPropertyName("sha1")]
    public string? Sha1 { get; init; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; init; }

    [JsonPropertyName("sha512")]
    public string? Sha512 { get; init; }
}

internal sealed record MrPackDependencies
{
    [JsonPropertyName("minecraft")]
    public string? Minecraft { get; init; }

    [JsonPropertyName("fabric-loader")]
    public string? FabricLoader { get; init; }

    [JsonPropertyName("forge")]
    public string? Forge { get; init; }

    [JsonPropertyName("neoforge")]
    public string? NeoForge { get; init; }

    [JsonPropertyName("quilt-loader")]
    public string? QuiltLoader { get; init; }
}

/// <summary>Which mod loader the pack uses, parsed from dependencies.</summary>
internal enum MrPackLoader
{
    Vanilla,
    Fabric,
    Forge,
    NeoForge,
    Quilt,
}
