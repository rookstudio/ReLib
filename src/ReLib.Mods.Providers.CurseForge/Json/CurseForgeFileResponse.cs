using System.Text.Json.Serialization;

namespace ReLib.Mods.Providers.CurseForge.Json;

internal sealed record CurseForgeFilesResponse
{
    [JsonPropertyName("data")]
    public required IReadOnlyList<CurseForgeFileData> Data { get; init; }
}

internal sealed record CurseForgeFileData
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("modId")]
    public int ModId { get; init; }

    [JsonPropertyName("displayName")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("fileName")]
    public required string FileName { get; init; }

    [JsonPropertyName("fileDate")]
    public DateTime FileDate { get; init; }

    [JsonPropertyName("fileLength")]
    public long FileLength { get; init; }

    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; init; }

    [JsonPropertyName("gameVersions")]
    public IReadOnlyList<string>? GameVersions { get; init; }

    [JsonPropertyName("hashes")]
    public IReadOnlyList<CurseForgeHash>? Hashes { get; init; }

    [JsonPropertyName("dependencies")]
    public IReadOnlyList<CurseForgeFileDependencyData>? Dependencies { get; init; }

    [JsonPropertyName("releaseType")]
    public int ReleaseType { get; init; }
}

internal sealed record CurseForgeFileDependencyData
{
    [JsonPropertyName("modId")]
    public int ModId { get; init; }

    [JsonPropertyName("relationType")]
    public int RelationType { get; init; }
}

internal sealed record CurseForgeHash
{
    [JsonPropertyName("value")]
    public required string Value { get; init; }

    [JsonPropertyName("algo")]
    public int Algo { get; init; }
}

internal sealed record CurseForgeFileInfo
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("displayName")]
    public required string DisplayName { get; init; }

    [JsonPropertyName("fileName")]
    public required string FileName { get; init; }

    [JsonPropertyName("fileDate")]
    public DateTime FileDate { get; init; }

    [JsonPropertyName("fileLength")]
    public long FileLength { get; init; }

    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; init; }

    [JsonPropertyName("gameVersions")]
    public IReadOnlyList<string>? GameVersions { get; init; }

    [JsonPropertyName("hashes")]
    public IReadOnlyList<CurseForgeHash>? Hashes { get; init; }
}

internal sealed record CurseForgeFileResponse
{
    [JsonPropertyName("data")]
    public required CurseForgeFileData Data { get; init; }
}
