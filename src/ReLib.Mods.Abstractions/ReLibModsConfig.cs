using System.Reflection;

namespace ReLib.Mods.Abstractions;

/// <summary>Global configuration for ReLib.Mods behaviour.</summary>
public sealed record ReLibModsConfig
{
    /// <summary>Product token published in the default User-Agent.</summary>
    private const string LibraryProductName = "ReLib.Mods";

    /// <summary>Contact route published in the default User-Agent. Modrinth's API terms
    /// require a descriptive User-Agent with a way to reach the author, and CurseForge's
    /// Core API expects the caller to identify itself; without a contact route a
    /// provider's only remedy for misbehaviour is a blanket block.</summary>
    private const string LibraryProjectUrl = "https://github.com/ReLauncherMC/ReLib.Mods";

    /// <summary>ReLib's own User-Agent product, version stamped from the assembly.
    /// The single authoritative place this library's HTTP identity is built.</summary>
    private static readonly string LibraryProduct = BuildLibraryProduct();

    private readonly string? _callerUserAgent;

    /// <summary>User-Agent header value for all HTTP requests.
    /// <para>Defaults to this library's own identity — product, assembly version, and
    /// project URL, e.g. <c>ReLib.Mods/0.2.0 (+https://github.com/ReLauncherMC/ReLib.Mods)</c>.</para>
    /// <para>Set this to the consuming application's own product token (e.g.
    /// <c>"MyLauncher/3.1 (+https://example.invalid/mylauncher)"</c>) to identify the
    /// launcher to the provider. The supplied value is <b>prepended</b>, not substituted:
    /// ReLib's own token is kept so provider APIs can still attribute the traffic to this
    /// library. A value that already carries ReLib's token is used verbatim, so the
    /// property round-trips.</para></summary>
    public string UserAgent
    {
        get => ComposeUserAgent(_callerUserAgent);
        init => _callerUserAgent = value;
    }

    /// <summary>Request timeout in seconds for provider API calls.</summary>
    public int ApiTimeoutSeconds { get; init; } = 15;

    /// <summary>Request timeout in seconds for file downloads.</summary>
    public int DownloadTimeoutSeconds { get; init; } = 120;

    /// <summary>Manifest file name used inside the mods directory when no explicit
    /// <c>manifestPath</c> is passed to <see cref="Providers.IModManager"/> methods.
    /// Consumers that keep the manifest outside the mods directory (e.g. next to the
    /// instance definition) pass an explicit path and never use this value.</summary>
    public string ManifestFileName { get; init; } = ".mods.json";

    /// <summary>Whether to enable in-memory caching of search results.</summary>
    public bool EnableSearchCache { get; init; } = true;

    /// <summary>Search cache TTL in seconds.</summary>
    public int SearchCacheTtlSeconds { get; init; } = 300;

    /// <summary>Maximum retry attempts for transient HTTP failures.</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>Base delay in ms for exponential backoff retry.</summary>
    public int RetryBaseDelayMs { get; init; } = 1000;

    /// <summary>If true, ModManager disposes its HttpClient on Dispose.
    /// Set to false when the HttpClient is shared externally.</summary>
    public bool OwnsHttpClient { get; init; } = true;

    /// <summary>This library's own User-Agent product token, without any caller prefix.
    /// Exposed for tests; consumers read the composed value from <see cref="UserAgent"/>.</summary>
    internal static string LibraryUserAgent => LibraryProduct;

    /// <summary>Combine an optional caller-supplied product with this library's own token.</summary>
    private static string ComposeUserAgent(string? callerProduct)
    {
        if (string.IsNullOrWhiteSpace(callerProduct))
            return LibraryProduct;

        var trimmed = callerProduct.Trim();

        // Already identifies ReLib (typically a value read back out of this property) —
        // appending again would stack duplicate tokens on every round trip.
        return trimmed.Contains(LibraryProductName + "/", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"{trimmed} {LibraryProduct}";
    }

    /// <summary>Build the library product token, taking the version from the assembly
    /// (MinVer stamps <see cref="AssemblyInformationalVersionAttribute"/>) so it never
    /// drifts from what actually shipped.</summary>
    private static string BuildLibraryProduct()
    {
        var assembly = typeof(ReLibModsConfig).Assembly;
        var version = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        // MinVer appends "+<commit sha>"; a commit hash is noise in a request header.
        var plus = version?.IndexOf('+', StringComparison.Ordinal) ?? -1;
        if (plus >= 0)
            version = version![..plus];

        version = version?.Trim();
        if (string.IsNullOrEmpty(version))
            version = assembly.GetName().Version?.ToString(3);

        // A User-Agent product version is a single token — never let stray whitespace
        // from an unusual stamp split it into a second product.
        var space = version?.IndexOf(' ', StringComparison.Ordinal) ?? -1;
        if (space >= 0)
            version = version![..space];

        if (string.IsNullOrEmpty(version))
            version = "0.0.0";

        return $"{LibraryProductName}/{version} (+{LibraryProjectUrl})";
    }
}
