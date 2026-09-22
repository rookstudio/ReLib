using System.Text.Json;

namespace ReLib.Content;

/// <summary>
/// Serializes a <see cref="ContentPack"/> to and from JSON — the portable contract for a
/// pack. Used by consumers to hand a pack to the installer, and by a platform backend to
/// describe a build. Artifacts and files live in separate arrays, so no type discrimination
/// is needed.
/// </summary>
public static class ContentPackJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Serializes a pack to indented JSON.</summary>
    public static string Serialize(ContentPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return JsonSerializer.Serialize(ToDto(pack), Options);
    }

    /// <summary>Deserializes a pack from JSON.</summary>
    /// <exception cref="JsonException">The JSON is malformed or missing required fields.</exception>
    public static ContentPack Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        var dto = JsonSerializer.Deserialize<PackDto>(json, Options)
            ?? throw new JsonException("Content pack JSON is empty.");
        if (string.IsNullOrWhiteSpace(dto.BaseVersion))
            throw new JsonException("Content pack JSON is missing 'baseVersion'.");
        return FromDto(dto);
    }

    private static PackDto ToDto(ContentPack pack) => new()
    {
        BaseVersion = pack.BaseVersion,
        Artifacts = pack.Artifacts.Select(a => new ArtifactDto
        {
            Path = a.Path,
            Sha256 = a.Sha256,
            Size = a.Size,
            DownloadUrl = a.DownloadUrl?.ToString(),
        }).ToList(),
        Files = pack.Files.Select(f => new FileDto
        {
            Path = f.Path,
            Sha256 = f.Sha256,
            Size = f.Size,
            DownloadUrl = f.DownloadUrl?.ToString(),
            ConflictMode = f.ConflictMode,
        }).ToList(),
    };

    private static ContentPack FromDto(PackDto dto) => new(
        BaseVersion: dto.BaseVersion!,
        Artifacts: (dto.Artifacts ?? []).Select(a => new Artifact(
            a.Path ?? throw new JsonException("Artifact is missing 'path'."),
            a.Sha256 ?? throw new JsonException("Artifact is missing 'sha256'."),
            a.Size,
            ParseUrl(a.DownloadUrl))).ToList(),
        Files: (dto.Files ?? []).Select(f => new ContentFile(
            f.Path ?? throw new JsonException("File is missing 'path'."),
            f.Sha256 ?? throw new JsonException("File is missing 'sha256'."),
            f.Size,
            ParseUrl(f.DownloadUrl),
            f.ConflictMode)).ToList());

    private static Uri? ParseUrl(string? value) =>
        string.IsNullOrEmpty(value) ? null : new Uri(value, UriKind.Absolute);

    private sealed class PackDto
    {
        public string? BaseVersion { get; set; }
        public List<ArtifactDto>? Artifacts { get; set; }
        public List<FileDto>? Files { get; set; }
    }

    private sealed class ArtifactDto
    {
        public string? Path { get; set; }
        public string? Sha256 { get; set; }
        public long Size { get; set; }
        public string? DownloadUrl { get; set; }
    }

    private sealed class FileDto
    {
        public string? Path { get; set; }
        public string? Sha256 { get; set; }
        public long Size { get; set; }
        public string? DownloadUrl { get; set; }
        public ContentConflictMode ConflictMode { get; set; }
    }
}
