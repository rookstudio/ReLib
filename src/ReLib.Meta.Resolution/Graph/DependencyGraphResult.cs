namespace ReLib.Meta.Resolution.Graph;

/// <summary>Result of a dependency graph resolution.</summary>
internal sealed record DependencyGraphResult
{
    /// <summary>All resolved components in topological order (by Order field).</summary>
    public required IReadOnlyList<MetaComponent> Components { get; init; }

    /// <summary>Components that were suggested but not required.</summary>
    public IReadOnlyList<MetaComponent> OptionalComponents { get; init; } = [];
}
