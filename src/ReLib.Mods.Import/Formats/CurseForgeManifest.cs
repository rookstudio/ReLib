using System.Text.Json.Serialization;

namespace ReLib.Mods.Import.Formats;

/// <summary>CurseForge modpack manifest format (<c>manifest.json</c> inside the ZIP).
/// See https://support.curseforge.com/en/support/solutions/articles/9000197321-curseforge-modpack-import-guide</summary>
internal sealed record CurseForgeManifest
{
    [JsonPropertyName("manifestType")]
    public required string ManifestType { get; init; }

    [JsonPropertyName("manifestVersion")]
    public int ManifestVersion { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("version")]
    public required string Version { get; init; }

    [JsonPropertyName("author")]
    public string? Author { get; init; }

    [JsonPropertyName("overrides")]
    public string? Overrides { get; init; }

    [JsonPropertyName("minecraft")]
    public required CurseForgeManifestMinecraft Minecraft { get; init; }

    [JsonPropertyName("files")]
    public required IReadOnlyList<CurseForgeManifestFile> Files { get; init; }
}

internal sealed record CurseForgeManifestMinecraft
{
    [JsonPropertyName("version")]
    public required string Version { get; init; }

    [JsonPropertyName("modLoaders")]
    public IReadOnlyList<CurseForgeModLoader>? ModLoaders { get; init; }
}

internal sealed record CurseForgeModLoader
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("primary")]
    public bool Primary { get; init; }
}

internal sealed record CurseForgeManifestFile
{
    [JsonPropertyName("projectID")]
    public int ProjectId { get; init; }

    [JsonPropertyName("fileID")]
    public int FileId { get; init; }

    [JsonPropertyName("required")]
    public bool Required { get; init; }
}
