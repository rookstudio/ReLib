namespace ReLib.Meta.Resolution.Graph;

/// <summary>Strategy for handling 'suggests' without exact version.</summary>
internal enum SuggestStrategy
{
    /// <summary>Use the version marked as recommended in the index.</summary>
    UseRecommended,
    /// <summary>Use the latest available version.</summary>
    UseLatest,
    /// <summary>Ignore suggests — skip optional dependencies.</summary>
    Ignore,
}

/// <summary>Strategy for handling 'recommends' references.</summary>
internal enum RecommendStrategy
{
    /// <summary>Apply recommended if available, otherwise skip.</summary>
    UseBestEffort,
    /// <summary>Ignore all recommendations.</summary>
    Ignore,
}

/// <summary>Configuration options for DependencyGraphResolver.</summary>
internal sealed record DependencyGraphResolverOptions
{
    /// <summary>Strategy for 'suggests' without exact version. Default: UseRecommended.</summary>
    public SuggestStrategy SuggestStrategy { get; init; } = SuggestStrategy.UseRecommended;

    /// <summary>Strategy for 'recommends'. Default: UseBestEffort (apply if available).</summary>
    public RecommendStrategy RecommendStrategy { get; init; } = RecommendStrategy.UseBestEffort;
}
