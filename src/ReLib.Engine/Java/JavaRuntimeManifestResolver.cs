using System.Text.Json;
using ReLib.Engine.Abstractions.Java;
using ReLib.Meta.Abstractions;

namespace ReLib.Engine.Java;

/// <summary>Resolves Mojang Java runtime manifests: lists available components
/// for the current OS, and fetches file manifests for a specific component.</summary>
internal sealed class JavaRuntimeManifestResolver : IJavaRuntimeManifestResolver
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

    /// <summary>Gets available Java runtime entries for the current operating system.
    /// <para>Merges the keys of <see cref="GetManifestOsKeys"/> in preference order, per component:
    /// the native key wins where it has a build, and an earlier-generation key fills the gaps. That
    /// per-component merge is the point — <c>mac-os-arm64</c> and <c>windows-arm64</c> carry the
    /// modern components but no <c>jre-legacy</c>, so an Apple Silicon machine launching 1.16.5
    /// must reach the <c>mac-os</c> build (which runs under Rosetta 2) while still preferring the
    /// native arm64 build for 1.17+. Returns an empty list when the platform has no Mojang runtime
    /// at all (ARM Linux) — the caller falls back to another source.</para></summary>
    public async Task<List<JavaManifestEntry>> GetRuntimesForCurrentOSAsync(CancellationToken ct = default)
    {
        var keys = GetManifestOsKeys(Platform.OsName, Platform.ArchName);
        if (keys.Length == 0)
            return [];

        // One fetch for the whole chain: the manifest carries every OS in a single document.
        using var doc = await FetchManifestAsync(ct).ConfigureAwait(false);

        var merged = new List<JavaManifestEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var key in keys)
        {
            foreach (var entry in ParseRuntimesForOS(doc.RootElement, key))
            {
                if (seen.Add(entry.Component))
                    merged.Add(entry);
            }
        }

        return merged;
    }

    /// <summary>Gets available Java runtime entries for one manifest OS key.
    /// <para><paramref name="os"/> is a key of Mojang's Java-runtime manifest
    /// (<c>"windows-x64"</c>, <c>"mac-os-arm64"</c>, <c>"linux-i386"</c>, …), which is a
    /// <em>different</em> vocabulary from the <c>rules[].os.name</c> values in
    /// <see cref="Platform.OsName"/>. Use <see cref="GetRuntimesForCurrentOSAsync"/> unless you
    /// mean a specific manifest key.</para></summary>
    public async Task<List<JavaManifestEntry>> GetRuntimesForOSAsync(string os, CancellationToken ct = default)
    {
        using var doc = await FetchManifestAsync(ct).ConfigureAwait(false);
        return ParseRuntimesForOS(doc.RootElement, os);
    }

    /// <summary>Parse one OS section of the manifest.
    /// <para>Each component maps to an <em>array</em> of runtime descriptors, not to a single
    /// object: <c>"jre-legacy": [{ "availability": …, "manifest": …, "version": … }]</c>. A
    /// component with no build for this OS is present as an empty array — that is how Mojang says
    /// "not available here", and it is skipped so the preference chain in
    /// <see cref="GetRuntimesForCurrentOSAsync"/> can move on to the next key rather than treating
    /// the key as a hit.</para></summary>
    private static List<JavaManifestEntry> ParseRuntimesForOS(JsonElement root, string os)
    {
        if (!root.TryGetProperty(os, out var osSection) ||
            osSection.ValueKind != JsonValueKind.Object)
            return [];

        var entries = new List<JavaManifestEntry>();

        foreach (var component in osSection.EnumerateObject())
        {
            var descriptor = FirstDescriptor(component.Value);
            if (descriptor == null)
                continue;

            string? manifestUrl = null;
            string? versionName = null;

            if (descriptor.Value.TryGetProperty("manifest", out var manifestProp) &&
                manifestProp.ValueKind == JsonValueKind.Object)
            {
                manifestUrl = manifestProp.TryGetProperty("url", out var urlProp)
                    ? urlProp.GetString()
                    : null;
            }

            if (descriptor.Value.TryGetProperty("version", out var versionProp) &&
                versionProp.ValueKind == JsonValueKind.Object)
            {
                versionName = versionProp.TryGetProperty("name", out var nameProp)
                    ? nameProp.GetString()
                    : null;
            }

            entries.Add(new JavaManifestEntry
            {
                Component = component.Name,
                Os = os,
                ManifestUrl = manifestUrl,
                VersionName = versionName,
            });
        }

        return entries;
    }

    /// <summary>The first runtime descriptor for a component, or null when the component carries no
    /// build for this OS. Tolerates a bare object in place of the documented single-element array so
    /// a metadata mirror that flattens the shape still resolves.</summary>
    private static JsonElement? FirstDescriptor(JsonElement componentValue)
    {
        if (componentValue.ValueKind == JsonValueKind.Object)
            return componentValue;

        if (componentValue.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var element in componentValue.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.Object)
                return element;
        }

        return null;
    }

    /// <summary>Fetch the file listing for a specific component manifest URL.
    /// Metadata is parsed only; artifact bodies are never requested by this method.</summary>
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
                && sizeProp.ValueKind == JsonValueKind.Number
                && sizeProp.TryGetInt64(out var parsedSize)
                ? parsedSize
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

    /// <summary>Map a Mojang <c>rules[].os.name</c> platform onto the Java-runtime manifest's own
    /// OS keys, in preference order.
    /// <para>The two manifests use different vocabularies: version metadata says
    /// <c>windows</c>/<c>linux</c>/<c>osx</c>, while the Java-runtime manifest says
    /// <c>windows-x64</c>/<c>linux-i386</c>/<c>mac-os-arm64</c>. Looking the platform name up
    /// directly finds nothing on Windows or macOS.</para>
    /// <para>ARM platforms return a chain because Mojang publishes only the newer components for
    /// them — <c>mac-os-arm64</c> and <c>windows-arm64</c> carry no <c>jre-legacy</c>, so anything
    /// before 1.17 has to use the x64 build under Rosetta 2 / Windows x64 emulation. ARM Linux
    /// returns an empty chain: Mojang publishes no runtime for it.</para></summary>
    internal static string[] GetManifestOsKeys(string osName, string archName) => osName switch
    {
        "windows" => archName == "x86" ? ["windows-x86"] : ["windows-x64"],
        "windows-arm64" => ["windows-arm64", "windows-x64"],
        "osx" => ["mac-os"],
        "osx-arm64" => ["mac-os-arm64", "mac-os"],
        "linux" => archName == "x86" ? ["linux-i386"] : ["linux"],
        // ARM and RISC-V Linux: no Mojang runtime exists for either. Empty chain, so the composite
        // source falls through to a vendor that does publish those builds.
        "linux-arm64" or "linux-arm32" or "linux-riscv64" => [],
        _ => ["linux"],
    };
}
