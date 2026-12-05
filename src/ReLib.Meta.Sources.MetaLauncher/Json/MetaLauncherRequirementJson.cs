namespace ReLib.Meta.Sources.MetaLauncher.Json;

internal sealed record MetaLauncherRequirementJson
{
    [JsonPropertyName("uid")] public string? Uid { get; init; }
    [JsonPropertyName("equals")] public string? ExactVersion { get; init; }
    [JsonPropertyName("suggests")] public string? Suggests { get; init; }
    [JsonPropertyName("compatible")] public string? Compatible { get; init; }
    [JsonPropertyName("recommends")] public string? Recommends { get; init; }
}
