namespace ReLib.Meta.Abstractions.Sourcing;

/// <summary>Contract for a metadata source. Implementations: MetaLauncherSource, MojangUpstreamSource, etc.</summary>
public interface IMetaSource
{
    /// <summary>List available component versions.</summary>
    Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default);

    /// <summary>Get full component metadata for a specific version.</summary>
    /// <returns>Component, or null if uid+version not found.</returns>
    Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default);
}
