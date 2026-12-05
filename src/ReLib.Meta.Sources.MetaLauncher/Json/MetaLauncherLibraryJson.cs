namespace ReLib.Meta.Sources.MetaLauncher.Json;

internal sealed record MetaLauncherLibraryJson
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("url")] public string? Url { get; init; }
    [JsonPropertyName("downloads")] public MetaLauncherDownloadsJson? Downloads { get; init; }
    [JsonPropertyName("rules")] public List<MetaLauncherRuleJson>? Rules { get; init; }
    [JsonPropertyName("natives")] public Dictionary<string, string>? Natives { get; init; }
    [JsonPropertyName("extract")] public MetaLauncherExtractJson? Extract { get; init; }
}

internal sealed record MetaLauncherDownloadsJson
{
    [JsonPropertyName("artifact")] public MetaLauncherArtifactJson? Artifact { get; init; }
    [JsonPropertyName("classifiers")] public Dictionary<string, MetaLauncherArtifactJson>? Classifiers { get; init; }
}

internal sealed record MetaLauncherArtifactJson
{
    [JsonPropertyName("path")] public string? Path { get; init; }
    [JsonPropertyName("sha1")] public string? Sha1 { get; init; }
    [JsonPropertyName("sha256")] public string? Sha256 { get; init; }
    [JsonPropertyName("size")] public long? Size { get; init; }
    [JsonPropertyName("url")] public string? Url { get; init; }
}

internal sealed record MetaLauncherRuleJson
{
    [JsonPropertyName("action")] public string? Action { get; init; }
    [JsonPropertyName("os")] public MetaLauncherOsJson? Os { get; init; }
    [JsonPropertyName("features")] public Dictionary<string, bool>? Features { get; init; }
}

internal sealed record MetaLauncherOsJson
{
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("version")] public string? Version { get; init; }
    [JsonPropertyName("arch")] public string? Arch { get; init; }
}

internal sealed record MetaLauncherExtractJson
{
    [JsonPropertyName("exclude")] public List<string>? Exclude { get; init; }
}
