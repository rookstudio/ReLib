using System.Text.Json.Serialization;

namespace ReLib.Mods.Providers.Modrinth.Json;

internal sealed record ModrinthSearchResponse
{
    [JsonPropertyName("hits")]
    public required IReadOnlyList<ModrinthSearchHit> Hits { get; init; }

    [JsonPropertyName("total_hits")]
    public int TotalHits { get; init; }

    [JsonPropertyName("offset")]
    public int Offset { get; init; }

    [JsonPropertyName("limit")]
    public int Limit { get; init; }
}

internal sealed record ModrinthSearchHit
{
    [JsonPropertyName("project_id")]
    public required string ProjectId { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("description")]
    public required string Description { get; init; }

    [JsonPropertyName("author")]
    public required string Author { get; init; }

    [JsonPropertyName("icon_url")]
    public string? IconUrl { get; init; }

    // The v2 search API does not return game_versions/loaders on hits — only version IDs
    // in "versions" — so those fields are intentionally not declared here.
    [JsonPropertyName("versions")]
    public IReadOnlyList<string>? Versions { get; init; }

    [JsonPropertyName("downloads")]
    public int Downloads { get; init; }

    [JsonPropertyName("slug")]
    public string? Slug { get; init; }

    [JsonPropertyName("latest_version")]
    public string? LatestVersion { get; init; }

    [JsonPropertyName("categories")]
    public IReadOnlyList<string>? Categories { get; init; }
}
