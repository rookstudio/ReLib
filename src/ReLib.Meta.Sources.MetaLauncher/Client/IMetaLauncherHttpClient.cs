namespace ReLib.Meta.Sources.MetaLauncher.Client;

/// <summary>Abstraction over HTTP for meta-launcher meta-launcher API.</summary>
public interface IMetaLauncherHttpClient
{
    /// <summary>GET a URL and return the response body as string.</summary>
    Task<string> GetStringAsync(string url, CancellationToken ct = default);

    /// <summary>GET a URL and return the trimmed body, or <c>null</c> when the resource is absent
    /// (any non-success status). Used for small sidecar files — a Maven <c>.sha1</c> — where a 404
    /// is an ordinary "this repository publishes no digest here" answer rather than a failure that
    /// should abort resolution. A default implementation exists so an existing double need not
    /// change; the production client overrides it to avoid throwing on a missing sidecar.</summary>
    Task<string?> TryGetStringAsync(string url, CancellationToken ct = default) =>
        GetStringAsync(url, ct)!;

    /// <summary>Return the exact byte size the server reports for <paramref name="url"/> via a HEAD
    /// request (its <c>Content-Length</c>), or <c>null</c> when it is unknown or the resource is
    /// absent. A Maven repository publishes no size sidecar, so an artifact's exact size — which the
    /// platform needs to bound the download — is only knowable from the transport. The default
    /// returns <c>null</c> so a test double opts out; the production client issues the HEAD.</summary>
    Task<long?> TryGetContentLengthAsync(string url, CancellationToken ct = default) =>
        Task.FromResult<long?>(null);

    /// <summary>GET the artifact at <paramref name="url"/> and return the SHA-1 hex digest of its
    /// bytes together with their exact count, or <c>null</c> when the artifact is absent. This is
    /// the trust-on-first-use fallback for an artifact a repository serves without publishing a
    /// <c>.sha1</c> sidecar (some relocated libraries in Forge's own Maven, for legacy versions):
    /// the promise becomes exactly what the canonical host served at resolve time, so the install
    /// and every later launch still verify each byte against it — only this first fetch is on trust.
    /// The default returns <c>null</c> so a test double opts out; the production client streams the
    /// body through a hash without buffering it whole.</summary>
    Task<(string Sha1, long Size)?> TryHashContentAsync(string url, CancellationToken ct = default) =>
        Task.FromResult<(string, long)?>(null);
}
