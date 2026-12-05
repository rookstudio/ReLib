using System.Text.Json.Serialization;

namespace ReLib.Mods.Providers.Modrinth.Json;

internal sealed record ModrinthVersionResponse
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("project_id")]
    public required string ProjectId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("version_number")]
    public required string VersionNumber { get; init; }

    [JsonPropertyName("game_versions")]
    public IReadOnlyList<string>? GameVersions { get; init; }

    [JsonPropertyName("loaders")]
    public IReadOnlyList<string>? Loaders { get; init; }

    [JsonPropertyName("files")]
    public required IReadOnlyList<ModrinthFileInfo> Files { get; init; }

    [JsonPropertyName("dependencies")]
    public IReadOnlyList<ModrinthDependency>? Dependencies { get; init; }

    [JsonPropertyName("date_published")]
    public DateTime DatePublished { get; init; }

    [JsonPropertyName("downloads")]
    public int Downloads { get; init; }
}

internal sealed record ModrinthFileInfo
{
    [JsonPropertyName("hashes")]
    public required ModrinthHashes Hashes { get; init; }

    [JsonPropertyName("url")]
    public required string Url { get; init; }

    [JsonPropertyName("filename")]
    public required string Filename { get; init; }

    [JsonPropertyName("primary")]
    public bool Primary { get; init; }

    [JsonPropertyName("size")]
    public long Size { get; init; }
}

internal sealed record ModrinthHashes
{
    [JsonPropertyName("sha1")]
    public string? Sha1 { get; init; }

    [JsonPropertyName("sha512")]
    public string? Sha512 { get; init; }
}

internal sealed record ModrinthDependency
{
    [JsonPropertyName("version_id")]
    public string? VersionId { get; init; }

    [JsonPropertyName("project_id")]
    public string? ProjectId { get; init; }

    [JsonPropertyName("dependency_type")]
    public required string DependencyType { get; init; }
}
