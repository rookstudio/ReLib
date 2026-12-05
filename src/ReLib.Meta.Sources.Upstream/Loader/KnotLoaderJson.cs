using System.Text.Json.Serialization;

namespace ReLib.Meta.Sources.Upstream.Loader;

/// <summary>Game version entry from the knot meta APIs (Fabric <c>/v2/versions/game</c>,
/// Quilt <c>/v3/versions/game</c>). Both APIs use the same wire shape.</summary>
internal sealed record KnotGameVersionJson
{
    [JsonPropertyName("version")] public string? Version { get; init; }
    [JsonPropertyName("stable")] public bool Stable { get; init; }
}

/// <summary>Entry in the loader list API response: {loader: {version, stable, ...}, ...}.
/// Both knot APIs use the same wire shape; extra fields are ignored.</summary>
internal sealed record KnotLoaderListEntryJson
{
    [JsonPropertyName("loader")] public KnotLoaderJson? Loader { get; init; }
}

internal sealed record KnotLoaderJson
{
    [JsonPropertyName("version")] public string? Version { get; init; }
    [JsonPropertyName("stable")] public bool Stable { get; init; } = true;
}
