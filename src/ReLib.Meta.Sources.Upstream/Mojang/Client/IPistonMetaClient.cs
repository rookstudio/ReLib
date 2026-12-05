namespace ReLib.Meta.Sources.Upstream.Mojang.Client;

/// <summary>HTTP client abstraction for Mojang's Piston meta API.</summary>
public interface IPistonMetaClient
{
    /// <summary>Fetches the version manifest.</summary>
    Task<string> GetManifestAsync(CancellationToken ct = default);

    /// <summary>Fetches a specific version JSON.</summary>
    Task<string> GetVersionAsync(string url, CancellationToken ct = default);
}
