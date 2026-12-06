namespace ReLib.Meta.Sources.Upstream.Mojang.Client;

/// <summary>HTTP client abstraction for Mojang's Piston meta API.</summary>
public interface IPistonMetaClient
{
    /// <summary>Fetches the version manifest.</summary>
    Task<string> GetManifestAsync(CancellationToken ct = default);

    /// <summary>Fetches a specific version JSON.</summary>
    Task<string> GetVersionAsync(string url, CancellationToken ct = default);

    /// <summary>Fetches a version JSON as the exact bytes the publisher served, so the caller can
    /// verify the manifest's digest before parsing it. The default implementation re-encodes the
    /// string for clients that only implement <see cref="GetVersionAsync"/>; the built-in
    /// <see cref="PistonMetaClient"/> returns the original bytes.</summary>
    /// <param name="url">Absolute URL from a manifest entry.</param>
    /// <param name="ct">Cancellation token.</param>
    async Task<byte[]> GetVersionBytesAsync(string url, CancellationToken ct = default)
    {
        var json = await GetVersionAsync(url, ct).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetBytes(json);
    }
}
