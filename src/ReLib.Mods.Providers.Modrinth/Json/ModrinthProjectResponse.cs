using System.Text.Json.Serialization;

namespace ReLib.Mods.Providers.Modrinth.Json;

internal sealed record ModrinthProjectResponse
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("slug")]
    public string? Slug { get; init; }

    [JsonPropertyName("title")]
    public required string Title { get; init; }

    [JsonPropertyName("description")]
    public required string Description { get; init; }

    [JsonPropertyName("body_url")]
    public string? BodyUrl { get; init; }

    [JsonPropertyName("published")]
    public DateTime Published { get; init; }

    [JsonPropertyName("updated")]
    public DateTime Updated { get; init; }

    [JsonPropertyName("client_side")]
    public string? ClientSide { get; init; }

    [JsonPropertyName("server_side")]
    public string? ServerSide { get; init; }

    [JsonPropertyName("downloads")]
    public int Downloads { get; init; }

    [JsonPropertyName("icon_url")]
    public string? IconUrl { get; init; }

    [JsonPropertyName("project_type")]
    public required string ProjectType { get; init; }

    [JsonPropertyName("loaders")]
    public IReadOnlyList<string>? Loaders { get; init; }

    [JsonPropertyName("game_versions")]
    public IReadOnlyList<string>? GameVersions { get; init; }

    [JsonPropertyName("categories")]
    public IReadOnlyList<string>? Categories { get; init; }

    [JsonPropertyName("versions")]
    public IReadOnlyList<string>? Versions { get; init; }
}
