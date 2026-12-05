namespace ReLib.TestKit.Fakes;

using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Sourcing;

/// <summary>In-memory IMetaSource for testing. No network or filesystem access.</summary>
public sealed class InMemoryMetaSource : IMetaSource
{
    private readonly Dictionary<(string uid, string version), MetaComponent> _components = new();
    private readonly Dictionary<(string uid, string version), (string? McVersion, string? McVersionRange, bool Recommended)>
        _indexMetadata = new();

    /// <summary>Adds or replaces a component by (uid, version).</summary>
    public void Add(MetaComponent component)
    {
        var key = (component.Uid, component.Version);
        _components[key] = component;
    }

    /// <summary>Adds multiple components.</summary>
    public void AddRange(IEnumerable<MetaComponent> components)
    {
        foreach (var c in components) Add(c);
    }

    /// <summary>Removes all components.</summary>
    public void Clear() => _components.Clear();

    /// <summary>Set the index-only constraint metadata a real source derives from a version's
    /// requirements. The component model itself does not carry these fields.</summary>
    public void SetIndexMetadata(
        string uid, string version, string? mcVersion = null,
        string? mcVersionRange = null, bool recommended = false)
        => _indexMetadata[(uid, version)] = (mcVersion, mcVersionRange, recommended);

    /// <summary>Gets the index of all registered components.</summary>
    public Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        var refs = _components.Values
            .Select(c => new MetaComponentRef
            {
                Uid = c.Uid,
                Version = c.Version,
                Name = c.Name,
                Kind = c.Kind,
                ReleaseType = c.ReleaseType,
                ReleaseTime = c.ReleaseTime,
            })
            .ToList()
            .AsReadOnly();

        return Task.FromResult<IReadOnlyList<MetaComponentRef>>(refs);
    }

    /// <summary>Gets a component by uid and version, or null if not found.</summary>
    public Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        var key = (uid, version);
        if (_components.TryGetValue(key, out var component))
            return Task.FromResult<MetaComponent?>(component);

        return Task.FromResult<MetaComponent?>(null);
    }
}
