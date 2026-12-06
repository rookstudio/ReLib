namespace ReLib.Meta.Sources.Upstream.Mojang.Json;

/// <summary>Mojang version-manifest root (piston-meta: /version_manifest.json).</summary>
public sealed record PistonManifestJson
{
    /// <summary>Latest release/snapshot ids.</summary>
    [JsonPropertyName("latest")] public PistonLatestJson? Latest { get; init; }

    /// <summary>All version entries.</summary>
    [JsonPropertyName("versions")] public List<PistonVersionEntryJson>? Versions { get; init; }
}

/// <summary>Latest release and snapshot version ids.</summary>
public sealed record PistonLatestJson
{
    /// <summary>Latest release version id.</summary>
    [JsonPropertyName("release")] public string? Release { get; init; }

    /// <summary>Latest snapshot version id.</summary>
    [JsonPropertyName("snapshot")] public string? Snapshot { get; init; }
}

/// <summary>A single entry in the version manifest.</summary>
public sealed record PistonVersionEntryJson
{
    /// <summary>Version id (e.g. "1.21.8").</summary>
    [JsonPropertyName("id")] public string? Id { get; init; }

    /// <summary>Release type (release/snapshot/old_beta/...).</summary>
    [JsonPropertyName("type")] public string? Type { get; init; }

    /// <summary>URL of the per-version JSON.</summary>
    [JsonPropertyName("url")] public string? Url { get; init; }

    /// <summary>SHA-1 of the per-version JSON, which is the digest a plan can be built from.</summary>
    [JsonPropertyName("sha1")] public string? Sha1 { get; init; }

    /// <summary>Publication time of the version JSON.</summary>
    [JsonPropertyName("time")] public string? Time { get; init; }

    /// <summary>Release time of the version itself.</summary>
    [JsonPropertyName("releaseTime")] public string? ReleaseTime { get; init; }
}

/// <summary>Mojang piston version JSON (the one per-version file).</summary>
public sealed record PistonVersionJson
{
    /// <summary>Version id (e.g. "1.21.8").</summary>
    [JsonPropertyName("id")] public string? Id { get; init; }

    /// <summary>Release type (release/snapshot/old_beta/...).</summary>
    [JsonPropertyName("type")] public string? Type { get; init; }

    /// <summary>Main class to launch.</summary>
    [JsonPropertyName("mainClass")] public string? MainClass { get; init; }

    /// <summary>Legacy single-string game arguments (pre-1.13).</summary>
    [JsonPropertyName("minecraftArguments")] public string? MinecraftArguments { get; init; }

    /// <summary>Structured game/JVM arguments (1.13+).</summary>
    [JsonPropertyName("arguments")] public PistonArgumentsJson? Arguments { get; init; }

    /// <summary>Libraries required on the launch classpath.</summary>
    [JsonPropertyName("libraries")] public List<PistonLibraryJson>? Libraries { get; init; }

    /// <summary>Asset index reference.</summary>
    [JsonPropertyName("assetIndex")] public PistonAssetIndexJson? AssetIndex { get; init; }

    /// <summary>Client/server artifact downloads.</summary>
    [JsonPropertyName("downloads")] public PistonDownloadsJson? Downloads { get; init; }

    /// <summary>Required Java major version.</summary>
    [JsonPropertyName("javaVersion")] public PistonJavaVersionJson? JavaVersion { get; init; }

    /// <summary>Parent version id when this version inherits another.</summary>
    [JsonPropertyName("inheritsFrom")] public string? InheritsFrom { get; init; }

    /// <summary>Release time of the version itself.</summary>
    [JsonPropertyName("releaseTime")] public string? ReleaseTime { get; init; }

    /// <summary>Publication time of the version JSON.</summary>
    [JsonPropertyName("time")] public string? Time { get; init; }
}

/// <summary>Structured game and JVM argument lists.</summary>
public sealed record PistonArgumentsJson
{
    /// <summary>Game arguments (positional, with rules).</summary>
    [JsonPropertyName("game")] public List<PistonArgumentJson>? Game { get; init; }

    /// <summary>JVM arguments (with rules).</summary>
    [JsonPropertyName("jvm")] public List<PistonArgumentJson>? Jvm { get; init; }
}

/// <summary>An argument token: literal value(s) plus optional OS/feature rules.</summary>
[JsonConverter(typeof(PistonArgumentConverter))]
public sealed record PistonArgumentJson
{
    /// <summary>Literal argument value(s); multiple entries mean separate tokens.</summary>
    public List<string>? Value { get; init; }

    /// <summary>Rules that gate whether this argument applies.</summary>
    public List<PistonRuleJson>? Rules { get; init; }
}

/// <summary>A rule gating an argument or library (action allow/disallow).</summary>
public sealed record PistonRuleJson
{
    /// <summary>Rule action: "allow" or "disallow".</summary>
    [JsonPropertyName("action")] public string? Action { get; init; }

    /// <summary>OS constraint, if any.</summary>
    [JsonPropertyName("os")] public PistonOsJson? Os { get; init; }

    /// <summary>Feature constraint map (e.g. is_demo_user).</summary>
    [JsonPropertyName("features")] public Dictionary<string, bool>? Features { get; init; }
}

/// <summary>OS name/arch constraint values.</summary>
public sealed record PistonOsJson
{
    /// <summary>OS name (windows/osx/linux).</summary>
    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>OS version constraint — a regular expression, e.g. <c>^10\.</c>.</summary>
    [JsonPropertyName("version")] public string? Version { get; init; }

    /// <summary>OS architecture (x86/arm64).</summary>
    [JsonPropertyName("arch")] public string? Arch { get; init; }
}

/// <summary>A library entry in the version JSON.</summary>
public sealed record PistonLibraryJson
{
    /// <summary>Maven coordinate (group:artifact:version[:classifier]).</summary>
    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>Artifact downloads (main + natives classifiers).</summary>
    [JsonPropertyName("downloads")] public PistonLibraryDownloadsJson? Downloads { get; init; }

    /// <summary>Rules gating this library's inclusion.</summary>
    [JsonPropertyName("rules")] public List<PistonRuleJson>? Rules { get; init; }

    /// <summary>Natives classifier map (os → classifier suffix).</summary>
    [JsonPropertyName("natives")] public Dictionary<string, string>? Natives { get; init; }

    /// <summary>Fallback repository URL for libraries without an explicit artifact download.</summary>
    [JsonPropertyName("url")] public string? Url { get; init; }

    /// <summary>Native extraction settings (legacy Mojang format).</summary>
    [JsonPropertyName("extract")] public PistonExtractJson? Extract { get; init; }
}

/// <summary>Native extraction settings (entries to exclude during extraction).</summary>
public sealed record PistonExtractJson
{
    /// <summary>Files/prefixes skipped during native extraction (e.g. <c>META-INF/</c>).</summary>
    [JsonPropertyName("exclude")] public List<string>? Exclude { get; init; }
}

/// <summary>Downloads for a library: main artifact plus natives classifiers.</summary>
public sealed record PistonLibraryDownloadsJson
{
    /// <summary>The main library artifact.</summary>
    [JsonPropertyName("artifact")] public PistonArtifactJson? Artifact { get; init; }

    /// <summary>Classifier → artifact map (natives, sources, javadoc).</summary>
    [JsonPropertyName("classifiers")] public Dictionary<string, PistonArtifactJson>? Classifiers { get; init; }
}

/// <summary>An artifact's download descriptor (hash, size, URL, path).</summary>
public sealed record PistonArtifactJson
{
    /// <summary>SHA-1 hash of the artifact.</summary>
    [JsonPropertyName("sha1")] public string? Sha1 { get; init; }

    /// <summary>Byte size of the artifact.</summary>
    [JsonPropertyName("size")] public long? Size { get; init; }

    /// <summary>Download URL of the artifact.</summary>
    [JsonPropertyName("url")] public string? Url { get; init; }

    /// <summary>Relative path under libraries/assets where the artifact is stored.</summary>
    [JsonPropertyName("path")] public string? Path { get; init; }
}

/// <summary>Asset index descriptor.</summary>
public sealed record PistonAssetIndexJson
{
    /// <summary>Asset index id (e.g. "1.21", "legacy").</summary>
    [JsonPropertyName("id")] public string? Id { get; init; }

    /// <summary>SHA-1 hash of the index JSON.</summary>
    [JsonPropertyName("sha1")] public string? Sha1 { get; init; }

    /// <summary>Byte size of the index JSON.</summary>
    [JsonPropertyName("size")] public long? Size { get; init; }

    /// <summary>Total byte size of all assets.</summary>
    [JsonPropertyName("totalSize")] public long? TotalSize { get; init; }

    /// <summary>Download URL of the index JSON.</summary>
    [JsonPropertyName("url")] public string? Url { get; init; }
}

/// <summary>Client/server artifact downloads for the version.</summary>
public sealed record PistonDownloadsJson
{
    /// <summary>Client JAR artifact.</summary>
    [JsonPropertyName("client")] public PistonArtifactJson? Client { get; init; }

    /// <summary>Server JAR artifact.</summary>
    [JsonPropertyName("server")] public PistonArtifactJson? Server { get; init; }

    /// <summary>Client mappings artifact (Mojang mappings).</summary>
    [JsonPropertyName("client_mappings")] public PistonArtifactJson? ClientMappings { get; init; }
}

/// <summary>Required Java runtime descriptor.</summary>
public sealed record PistonJavaVersionJson
{
    /// <summary>Java runtime component name (e.g. "jre-legacy").</summary>
    [JsonPropertyName("component")] public string? Component { get; init; }

    /// <summary>Required major version (e.g. 21).</summary>
    [JsonPropertyName("majorVersion")] public int MajorVersion { get; init; }
}
