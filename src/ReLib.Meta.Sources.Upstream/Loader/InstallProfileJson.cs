using System.Text.Json;

namespace ReLib.Meta.Sources.Upstream.Loader;

/// <summary>The installer's <c>install_profile.json</c>: the authoritative description of the
/// processors Forge/NeoForge need to turn a vanilla profile into a launchable one.</summary>
internal sealed record InstallProfileJson
{
    [JsonPropertyName("spec")] public int Spec { get; init; }
    [JsonPropertyName("profile")] public string? Profile { get; init; }
    [JsonPropertyName("version")] public string? Version { get; init; }
    [JsonPropertyName("minecraft")] public string? Minecraft { get; init; }
    [JsonPropertyName("data")] public Dictionary<string, JsonElement>? Data { get; init; }
    [JsonPropertyName("processors")] public List<InstallProfileProcessorJson>? Processors { get; init; }
    [JsonPropertyName("libraries")] public List<Mojang.Json.PistonLibraryJson>? Libraries { get; init; }
}

internal sealed record InstallProfileProcessorJson
{
    [JsonPropertyName("sides")] public List<string>? Sides { get; init; }
    [JsonPropertyName("jar")] public string? Jar { get; init; }
    [JsonPropertyName("classpath")] public List<string>? Classpath { get; init; }
    [JsonPropertyName("args")] public List<string>? Args { get; init; }
    [JsonPropertyName("outputs")] public Dictionary<string, string>? Outputs { get; init; }
}
