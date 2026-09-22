using System.Text.Json.Serialization;
using ReLib.Engine.Java.Sources;

namespace ReLib.Engine.Java.Models;

/// <summary>An asset entry from the Adoptium API v3 response.</summary>
internal sealed record AdoptiumAsset
{
    [JsonPropertyName("binary")] public AdoptiumBinary? Binary { get; init; }
    [JsonPropertyName("version")] public AdoptiumVersion? Version { get; init; }
    [JsonPropertyName("release_name")] public string? ReleaseName { get; init; }
    [JsonPropertyName("vendor")] public string? Vendor { get; init; }
}

internal sealed record AdoptiumBinary
{
    [JsonPropertyName("package")] public AdoptiumPackage? Package { get; init; }
    [JsonPropertyName("os")] public string? Os { get; init; }
    [JsonPropertyName("architecture")] public string? Architecture { get; init; }
    [JsonPropertyName("image_type")] public string? ImageType { get; init; }
    [JsonPropertyName("jvm_impl")] public string? JvmImpl { get; init; }
    [JsonPropertyName("heap_size")] public string? HeapSize { get; init; }
}

internal sealed record AdoptiumPackage
{
    [JsonPropertyName("link")] public string? Link { get; init; }
    [JsonPropertyName("checksum")] public string? Checksum { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("size")] public long Size { get; init; }
}

internal sealed record AdoptiumVersion
{
    [JsonPropertyName("major")] public int Major { get; init; }
    [JsonPropertyName("minor")] public int Minor { get; init; }
    [JsonPropertyName("security")] public int Security { get; init; }
    [JsonPropertyName("build")] public int Build { get; init; }
    [JsonPropertyName("semver")] public string? Semver { get; init; }
    [JsonPropertyName("openjdk_version")] public string? OpenJdkVersion { get; init; }
}

/// <summary>Configuration options for <see cref="AdoptiumJavaRuntimeSource"/>.</summary>
internal sealed record AdoptiumJavaSourceOptions
{
    /// <summary>Image type: "jre" or "jdk". Default "jre".</summary>
    public string ImageType { get; init; } = "jre";

    /// <summary>Vendor filter. Default "eclipse".</summary>
    public string Vendor { get; init; } = "eclipse";

    /// <summary>JVM implementation. Default "hotspot".</summary>
    public string JvmImpl { get; init; } = "hotspot";

    /// <summary>Major versions this source is willing to download.
    /// The source will try each version from <c>requirement.MajorVersions</c>
    /// that intersects this set, in requirement order. If the requirement lists
    /// no major versions, all supported versions are tried in descending order.</summary>
    public IReadOnlySet<int> SupportedMajorVersions { get; init; } = new HashSet<int> { 8, 11, 17, 21, 25 };

    /// <summary>Timeout for API requests. Default 15s.</summary>
    public TimeSpan ApiTimeout { get; init; } = TimeSpan.FromSeconds(15);
}
