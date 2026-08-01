using System.Text.Json;
using ReLib.Engine.Abstractions.Java;
using ReLib.Meta.Abstractions;

namespace ReLib.Engine.Java;

/// <summary>Resolves Mojang Java runtime manifests: lists available components
/// for the current OS, and fetches file manifests for a specific component.</summary>
public sealed class JavaRuntimeManifestResolver : IJavaRuntimeManifestResolver
{
    private readonly HttpClient _http;
    private readonly string _manifestUrl;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Mojang's Java runtime manifest URL. Used by the default constructor;
    /// override via <c>JavaRuntimeManifestResolver(http, manifestUrl)</c>.</summary>
    private const string DefaultManifestUrl =
        "https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json";

    /// <param name="http">HttpClient used for manifest requests.</param>
    public JavaRuntimeManifestResolver(HttpClient http)
        : this(http, DefaultManifestUrl)
    {
    }

    /// <param name="http">HttpClient used for manifest requests.</param>
    /// <param name="manifestUrl">Override manifest URL.</param>
    public JavaRuntimeManifestResolver(HttpClient http, string manifestUrl)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _manifestUrl = manifestUrl ?? throw new ArgumentNullException(nameof(manifestUrl));
    }

    /// <summary>Gets available Java runtime entries for the current operating system.</summary>
    public async Task<List<JavaManifestEntry>> GetRuntimesForCurrentOSAsync(CancellationToken ct = default)
    {
        var osName = GetCurrentOSName();
        return await GetRuntimesForOSAsync(osName, ct).ConfigureAwait(false);
    }

    /// <summary>Gets available Java runtime entries for a specific OS name.</summary>
    public async Task<List<JavaManifestEntry>> GetRuntimesForOSAsync(string os, CancellationToken ct = default)
    {
        var doc = await FetchManifestAsync(ct).ConfigureAwait(false);
        var root = doc.RootElement;

        if (!root.TryGetProperty(os, out var osSection))
            return [];

        var entries = new List<JavaManifestEntry>();

        foreach (var component in osSection.EnumerateObject())
        {
            var componentName = component.Name;

            string? manifestUrl = null;
            string? versionName = null;

            if (component.Value.TryGetProperty("manifest", out var manifestProp))
            {
                manifestUrl = manifestProp.TryGetProperty("url", out var urlProp)
                    ? urlProp.GetString()
                    : null;
            }

            if (component.Value.TryGetProperty("version", out var versionProp))
            {
                versionName = versionProp.TryGetProperty("name", out var nameProp)
                    ? nameProp.GetString()
                    : null;
            }

            entries.Add(new JavaManifestEntry
            {
                Component = componentName,
                Os = os,
                ManifestUrl = manifestUrl,
                VersionName = versionName,
            });
        }

        doc.Dispose();
        return entries;
    }

    /// <summary>Fetch the file listing for a specific component manifest URL.</summary>
    public async Task<List<JavaFileEntry>> GetFilesAsync(string manifestUrl, CancellationToken ct = default)
    {
        var response = await _http.GetStringAsync(manifestUrl, ct).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(response);
        return ParseJavaFilesFromManifest(doc);
    }

    /// <summary>Find a component by name on the current OS and return its runtime info.
    /// Returns null when the component is unknown or has no downloadable manifest.</summary>
    public async Task<JavaRuntimeInfo?> FindComponentAsync(string componentName, CancellationToken ct = default)
    {
        var runtimes = await GetRuntimesForCurrentOSAsync(ct).ConfigureAwait(false);
        var target = runtimes.FirstOrDefault(r =>
            r.Component.Equals(componentName, StringComparison.OrdinalIgnoreCase));
        if (target?.ManifestUrl == null) return null;

        return new JavaRuntimeInfo
        {
            ComponentName = target.Component,
            ManifestUrl = target.ManifestUrl,
        };
    }

    // ── Private ──────────────────────────────────────────────

    private async Task<JsonDocument> FetchManifestAsync(CancellationToken ct)
    {
        var response = await _http.GetStringAsync(_manifestUrl, ct).ConfigureAwait(false);
        return JsonDocument.Parse(response);
    }

    private static List<JavaFileEntry> ParseJavaFilesFromManifest(JsonDocument doc)
    {
        var result = new List<JavaFileEntry>();

        if (!doc.RootElement.TryGetProperty("files", out var filesProp))
            return result;

        foreach (var fileProp in filesProp.EnumerateObject())
        {
            var name = fileProp.Name; // relative path like "bin/java"
            var value = fileProp.Value;

            var type = value.TryGetProperty("type", out var typeProp)
                ? typeProp.GetString()
                : null;

            // Only "file" type entries with a raw download
            if (type != "file") continue;

            var executable = value.TryGetProperty("executable", out var execProp)
                && execProp.GetBoolean();

            // Try "raw" download first, fallback to "lzma"
            JsonElement? downloadsNode = null;
            if (value.TryGetProperty("downloads", out var downloadsProp))
            {
                if (downloadsProp.TryGetProperty("raw", out var rawProp))
                    downloadsNode = rawProp;
                else if (downloadsProp.TryGetProperty("lzma", out var lzmaProp))
                    downloadsNode = lzmaProp;
            }

            if (downloadsNode == null) continue;

            var url = downloadsNode.Value.TryGetProperty("url", out var urlProp)
                ? urlProp.GetString()
                : null;

            var sha1 = downloadsNode.Value.TryGetProperty("sha1", out var sha1Prop)
                ? sha1Prop.GetString()
                : null;

            var size = downloadsNode.Value.TryGetProperty("size", out var sizeProp)
                ? sizeProp.GetInt64()
                : 0L;

            if (string.IsNullOrEmpty(url)) continue;

            result.Add(new JavaFileEntry
            {
                Name = name,
                Url = url,
                Sha1 = sha1,
                Size = size,
                Executable = executable,
            });
        }

        return result;
    }

    private static string GetCurrentOSName() => Platform.OsName;
}
