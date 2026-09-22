using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Java;
using ReLib.Meta.Abstractions.Sourcing;

namespace ReLib;

/// <summary>Metadata source configuration.</summary>
public sealed record MetaConfig
{
    /// <summary>Metadata source (e.g. MetaLauncherSource, MojangUpstreamSource).</summary>
    public IMetaSource? Source { get; init; }

    /// <summary>Optional disk cache directory for metadata JSON responses. Entries are keyed by
    /// component uid and version only, not by source, so a launcher that switches between source
    /// chains should give each chain its own directory.</summary>
    public string? CacheDirectory { get; init; }

    /// <summary>How long a cached component is served before it is revalidated against the source.
    /// Metadata for a pinned version is effectively immutable, so the default is deliberately long
    /// (30 days): repeated launches never touch the network, while a meta-repository correction is
    /// still picked up eventually. <see cref="TimeSpan.Zero"/> revalidates on every call;
    /// <see cref="TimeSpan.MaxValue"/> makes the cache strictly offline. Null uses the default.</summary>
    public TimeSpan? ComponentCacheLifetime { get; init; }

    /// <summary>How long a cached source index is served before it is revalidated. The index is
    /// mutable — new versions appear in it — so the default is one hour. Null uses the default.
    /// When the source is unreachable a stale index is served regardless, so that an installed
    /// instance stays launchable offline.</summary>
    public TimeSpan? IndexCacheLifetime { get; init; }
}

/// <summary>Java runtime settings.</summary>
public sealed record JavaConfig
{
    /// <summary>Custom Java locator. If null, default JavaRuntimeLocator is used.</summary>
    public IJavaRuntimeLocator? Locator { get; init; }

    /// <summary>Custom Java runtime download source(s). If null, the default chain
    /// (Mojang → Adoptium) is used. Set to override with specific sources or ordering.</summary>
    public IJavaRuntimeSource? RuntimeSource { get; init; }
}

/// <summary>Authentication settings.</summary>
public sealed record AuthConfig
{
    /// <summary>Pre-existing session. If set, Authenticator is not called.</summary>
    public AuthSession? Session { get; init; }

    /// <summary>Authenticator to produce a session. Used only if Session is null.</summary>
    public IAuthenticator? Authenticator { get; init; }
}
