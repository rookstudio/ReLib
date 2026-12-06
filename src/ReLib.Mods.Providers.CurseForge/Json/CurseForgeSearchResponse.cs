using System.Text.Json.Serialization;

namespace ReLib.Mods.Providers.CurseForge.Json;

internal sealed record CurseForgeSearchResponse
{
    [JsonPropertyName("data")]
    public required IReadOnlyList<CurseForgeModData> Data { get; init; }

    [JsonPropertyName("pagination")]
    public CurseForgePagination? Pagination { get; init; }
}

internal sealed record CurseForgeModData
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("slug")]
    public required string Slug { get; init; }

    [JsonPropertyName("summary")]
    public required string Summary { get; init; }

    [JsonPropertyName("authors")]
    public IReadOnlyList<CurseForgeAuthor>? Authors { get; init; }

    [JsonPropertyName("logo")]
    public CurseForgeLogo? Logo { get; init; }

    [JsonPropertyName("classId")]
    public int? ClassId { get; init; }

    [JsonPropertyName("downloadCount")]
    public double DownloadCount { get; init; }

    [JsonPropertyName("latestFiles")]
    public IReadOnlyList<CurseForgeFileInfo>? LatestFiles { get; init; }

    [JsonPropertyName("gameVersions")]
    public IReadOnlyList<string>? GameVersions { get; init; }

    [JsonPropertyName("categories")]
    public IReadOnlyList<CurseForgeCategory>? Categories { get; init; }

    [JsonPropertyName("links")]
    public CurseForgeLinks? Links { get; init; }

    [JsonPropertyName("dateModified")]
    public DateTime DateModified { get; init; }

    [JsonPropertyName("isAvailable")]
    public bool IsAvailable { get; init; }

    /// <summary>The author's third-party distribution opt-out. <c>false</c> means the mod
    /// must not be downloaded by anything but CurseForge's own clients. Nullable because the
    /// API omits it on some responses — an absent value is "unknown", never "permitted".</summary>
    [JsonPropertyName("allowModDistribution")]
    public bool? AllowModDistribution { get; init; }
}

internal sealed record CurseForgeAuthor
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("url")]
    public string? Url { get; init; }
}

internal sealed record CurseForgeLogo
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("url")]
    public required string Url { get; init; }

    [JsonPropertyName("thumbnailUrl")]
    public string? ThumbnailUrl { get; init; }
}

internal sealed record CurseForgeLinks
{
    [JsonPropertyName("websiteUrl")]
    public string? WebsiteUrl { get; init; }

    [JsonPropertyName("wikiUrl")]
    public string? WikiUrl { get; init; }

    [JsonPropertyName("issuesUrl")]
    public string? IssuesUrl { get; init; }

    [JsonPropertyName("sourceUrl")]
    public string? SourceUrl { get; init; }
}

internal sealed record CurseForgeCategory
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("slug")]
    public required string Slug { get; init; }
}

internal sealed record CurseForgePagination
{
    [JsonPropertyName("index")]
    public int Index { get; init; }

    [JsonPropertyName("pageSize")]
    public int PageSize { get; init; }

    [JsonPropertyName("resultCount")]
    public int ResultCount { get; init; }

    [JsonPropertyName("totalCount")]
    public long TotalCount { get; init; }
}
