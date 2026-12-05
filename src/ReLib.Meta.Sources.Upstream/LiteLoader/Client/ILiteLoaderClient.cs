namespace ReLib.Meta.Sources.Upstream.LiteLoader.Client;

/// <summary>Fetches the LiteLoader versions manifest.</summary>
public interface ILiteLoaderClient
{
    /// <summary>Fetch the LiteLoader versions manifest.</summary>
    Task<string> GetManifestAsync(CancellationToken ct = default);
}
