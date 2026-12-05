namespace ReLib.Meta.Sources.MetaLauncher.Json;

internal sealed record MetaLauncherAssetIndexJson
{
    [JsonPropertyName("id")] public string? Id { get; init; }
    [JsonPropertyName("sha1")] public string? Sha1 { get; init; }
    [JsonPropertyName("size")] public long? Size { get; init; }
    [JsonPropertyName("totalSize")] public long? TotalSize { get; init; }
    [JsonPropertyName("url")] public string? Url { get; init; }
}

internal sealed record MetaLauncherIndexJson
{
    [JsonPropertyName("formatVersion")] public int FormatVersion { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("uid")] public string? Uid { get; init; }
    [JsonPropertyName("recommended")] public bool Recommended { get; init; }
    [JsonPropertyName("version")] public string? Version { get; init; }
    [JsonPropertyName("releaseTime")] public string? ReleaseTime { get; init; }
    [JsonPropertyName("type")] public string? Type { get; init; }
}
