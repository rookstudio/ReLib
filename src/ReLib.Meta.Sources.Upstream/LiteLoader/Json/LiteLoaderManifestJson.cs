using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReLib.Meta.Sources.Upstream.LiteLoader.Json;

/// <summary>LiteLoader version manifest root (dl.liteloader.com/versions/versions.json).</summary>
public sealed record LiteLoaderManifestJson
{
    /// <summary>Game version → per-version loader info.</summary>
    [JsonPropertyName("versions")] public Dictionary<string, LiteLoaderMcVersionJson>? Versions { get; init; }
}

/// <summary>Loader info for one Minecraft version.</summary>
public sealed record LiteLoaderMcVersionJson
{
    /// <summary>Stable artifacts stream (releases).</summary>
    [JsonPropertyName("artefacts")] public LiteLoaderStreamJson? Artefacts { get; init; }

    /// <summary>Snapshot artifacts stream (unstable builds).</summary>
    [JsonPropertyName("snapshots")] public LiteLoaderStreamJson? Snapshots { get; init; }
}

/// <summary>A release stream (snapshots or artefacts). Contains a shared library list plus
/// one artifact map per Maven coordinate (e.g. <c>com.mumfrey:liteloader</c>).</summary>
[JsonConverter(typeof(LiteLoaderStreamConverter))]
public sealed record LiteLoaderStreamJson
{
    /// <summary>Libraries shared by every build in this stream.</summary>
    public List<LiteLoaderLibraryJson>? Libraries { get; init; }

    /// <summary>Maven coordinate → build lookup. The inner dictionary is keyed by md5 hash,
    /// plus a <c>latest</c> alias to the newest build.</summary>
    public Dictionary<string, Dictionary<string, LiteLoaderBuildJson>>? Artifacts { get; init; }
}

/// <summary>A concrete LiteLoader build.</summary>
public sealed record LiteLoaderBuildJson
{
    /// <summary>Tweak class passed to the LaunchWrapper tier.</summary>
    [JsonPropertyName("tweakClass")] public string? TweakClass { get; init; }

    /// <summary>Build-specific libraries.</summary>
    [JsonPropertyName("libraries")] public List<LiteLoaderLibraryJson>? Libraries { get; init; }

    /// <summary>Stream name ("RELEASE" or "SNAPSHOT").</summary>
    [JsonPropertyName("stream")] public string? Stream { get; init; }

    /// <summary>Artifact file name.</summary>
    [JsonPropertyName("file")] public string? File { get; init; }

    /// <summary>Loader version (e.g. "1.12.2-SNAPSHOT").</summary>
    [JsonPropertyName("version")] public string? Version { get; init; }

    /// <summary>Full build id (e.g. "1.12.2-SNAPSHOT-r4CC2BB0-b4-4").</summary>
    [JsonPropertyName("build")] public string? Build { get; init; }

    /// <summary>md5 hash of the artifact.</summary>
    [JsonPropertyName("md5")] public string? Md5 { get; init; }

    /// <summary>Unix timestamp of the build.</summary>
    [JsonPropertyName("timestamp")] public string? Timestamp { get; init; }
}

/// <summary>A LiteLoader library entry.</summary>
public sealed record LiteLoaderLibraryJson
{
    /// <summary>Maven coordinate (group:artifact:version).</summary>
    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>Repository URL to resolve the library from; defaults to LiteLoader's repo.</summary>
    [JsonPropertyName("url")] public string? Url { get; init; }
}

/// <summary>Deserializes a stream object: the fixed <c>libraries</c> property, and every other
/// key as an artifact map (Maven coordinate → md5/latest → build).</summary>
public sealed class LiteLoaderStreamConverter : JsonConverter<LiteLoaderStreamJson>
{
    /// <inheritdoc/>
    public override LiteLoaderStreamJson Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;

        List<LiteLoaderLibraryJson>? libraries = null;
        var artifacts = new Dictionary<string, Dictionary<string, LiteLoaderBuildJson>>();

        foreach (var prop in root.EnumerateObject())
        {
            if (prop.NameEquals("libraries"))
            {
                libraries = prop.Value.Deserialize<List<LiteLoaderLibraryJson>>(options);
                continue;
            }

            var builds = new Dictionary<string, LiteLoaderBuildJson>(StringComparer.Ordinal);
            foreach (var entry in prop.Value.EnumerateObject())
            {
                var build = entry.Value.Deserialize<LiteLoaderBuildJson>(options);
                if (build != null)
                    builds[entry.Name] = build;
            }

            artifacts[prop.Name] = builds;
        }

        return new LiteLoaderStreamJson { Libraries = libraries, Artifacts = artifacts };
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, LiteLoaderStreamJson value, JsonSerializerOptions options)
        => throw new NotSupportedException("LiteLoaderStreamJson serialization is not supported.");
}
