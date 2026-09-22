using ReLib.Meta.Abstractions.Components;

namespace ReLib.Engine.Abstractions.Launch;

/// <summary>Selects the <see cref="ILaunchTierStrategy"/> for a profile's <see cref="LaunchTier"/>.
/// A real seam: the launch module depends on this interface, the composition root assembles
/// the default set, and callers override or extend it (e.g. a new loader family) without
/// touching the module.</summary>
public interface ILaunchTierStrategies
{
    /// <summary>Resolve the strategy for a tier, or throw when none is registered.</summary>
    ILaunchTierStrategy Resolve(LaunchTier tier);
}
