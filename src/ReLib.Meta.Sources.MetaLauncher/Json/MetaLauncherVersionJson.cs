namespace ReLib.Meta.Sources.MetaLauncher.Json;

internal sealed record MetaLauncherVersionJson
{
    [JsonPropertyName("formatVersion")] public int FormatVersion { get; init; }
    [JsonPropertyName("uid")] public string? Uid { get; init; }
    [JsonPropertyName("version")] public string? Version { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("order")] public int? Order { get; init; }
    [JsonPropertyName("mainClass")] public string? MainClass { get; init; }
    [JsonPropertyName("minecraftArguments")] public string? MinecraftArguments { get; init; }
    [JsonPropertyName("+tweakers")] public List<string>? Tweakers { get; init; }
    [JsonPropertyName("+agents")] public List<string>? Agents { get; init; }
    [JsonPropertyName("+traits")] public List<string>? Traits { get; init; }
    [JsonPropertyName("arguments")] public MetaLauncherArgumentsJson? Arguments { get; init; }
    [JsonPropertyName("requires")] public List<MetaLauncherRequirementJson>? Requires { get; init; }
    [JsonPropertyName("recommends")] public List<MetaLauncherRequirementJson>? Recommends { get; init; }
    [JsonPropertyName("libraries")] public List<MetaLauncherLibraryJson>? Libraries { get; init; }
    [JsonPropertyName("mavenFiles")] public List<MetaLauncherLibraryJson>? MavenFiles { get; init; }
    [JsonPropertyName("assetIndex")] public MetaLauncherAssetIndexJson? AssetIndex { get; init; }
    [JsonPropertyName("compatibleJavaMajors")] public List<int>? CompatibleJavaMajors { get; init; }
    [JsonPropertyName("compatibleJavaName")] public string? CompatibleJavaName { get; init; }
    [JsonPropertyName("releaseTime")] public string? ReleaseTime { get; init; }
    [JsonPropertyName("type")] public string? Type { get; init; }
    [JsonPropertyName("mainJar")] public MetaLauncherMainJarJson? MainJar { get; init; }
}

internal sealed record MetaLauncherArgumentsJson
{
    [JsonPropertyName("game")] public List<MetaLauncherArgumentJson>? Game { get; init; }
    [JsonPropertyName("jvm")] public List<MetaLauncherArgumentJson>? Jvm { get; init; }
}

internal sealed record MetaLauncherArgumentJson
{
    /// <summary>The argument value(s). meta-launcher metadata uses both <c>"value"</c> (singular, for
    /// object-type entries with rules) and <c>"values"</c> (plural, for Mojang format).</summary>
    [JsonPropertyName("value")]
    [JsonConverter(typeof(MetaLauncherArgumentValueConverter))]
    public List<string> Values { get; init; } = [];
    public List<MetaLauncherRuleJson>? Rules { get; init; }
}

internal sealed record MetaLauncherMainJarJson
{
    [JsonPropertyName("downloads")] public MetaLauncherDownloadsJson? Downloads { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
}
