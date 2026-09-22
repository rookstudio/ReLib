using ReLib.Engine.Abstractions.Launch;
using ReLib.Meta.Abstractions.Components;

namespace ReLib.Engine.Launch.Tiers;

/// <summary>Selects the <see cref="ILaunchTierStrategy"/> for a profile's <see cref="LaunchTier"/>.
/// Holds the built-in strategies as an explicit tier → strategy table — a tier is mapped to
/// behavior, not to a class per enum value — and lets callers override or extend the set
/// (e.g. a new loader family) without touching the executor.</summary>
internal sealed class LaunchTierStrategies : ILaunchTierStrategies
{
    private readonly IReadOnlyDictionary<LaunchTier, ILaunchTierStrategy> _byTier;

    /// <summary>Build from an explicit set of tier-tagged strategies. The last entry for a
    /// tier wins, so callers can override a built-in by appending their own.</summary>
    public LaunchTierStrategies(IEnumerable<(LaunchTier Tier, ILaunchTierStrategy Strategy)> strategies)
    {
        var map = new Dictionary<LaunchTier, ILaunchTierStrategy>();
        foreach (var (tier, strategy) in strategies)
            map[tier] = strategy;
        _byTier = map;
    }

    /// <summary>The default table covering every built-in tier. LaunchWrapper shares the
    /// plain-classpath mechanism with Vanilla — one strategy instance, two tier entries.
    /// Strategy instances are stateless singletons — allocate once, reuse forever.</summary>
    private static readonly (LaunchTier, ILaunchTierStrategy)[] DefaultTable =
    [
        (LaunchTier.Vanilla, new VanillaTierStrategy()),
        (LaunchTier.LaunchWrapper, new VanillaTierStrategy()),
        (LaunchTier.ModLauncher, new ModLauncherTierStrategy()),
    ];

    /// <summary>Create the default strategy table covering every built-in tier.</summary>
    public static LaunchTierStrategies CreateDefault() => new(DefaultTable);

    /// <summary>Resolve the strategy for a tier, or throw if none is registered.</summary>
    public ILaunchTierStrategy Resolve(LaunchTier tier) =>
        _byTier.TryGetValue(tier, out var strategy)
            ? strategy
            : throw new InvalidOperationException($"No launch strategy registered for tier '{tier}'.");
}
