namespace ReLib.Meta.Sources.Upstream.Shared;

/// <summary>
/// The single home for launch-tier classification in the Upstream module: which main class
/// implies which <see cref="LaunchTier"/>. Every loader shape (piston knot loaders, maven
/// installer-jar loaders, the litemod shape) derives its tier from this rule so the
/// classification can never drift between loaders.
/// </summary>
internal static class LaunchTierRules
{
    /// <summary>
    /// Classify a launch tier from the profile's main class.
    /// </summary>
    public static LaunchTier? DetermineTier(string? mainClass)
    {
        // ModLauncher/BootstrapLauncher (modern Forge 1.17+, NeoForge, ForgeWrapper)
        if (mainClass?.Contains("forgewrapper", StringComparison.OrdinalIgnoreCase) == true
            || mainClass?.Contains("bootstraplauncher", StringComparison.OrdinalIgnoreCase) == true
            || mainClass?.Contains("modlauncher", StringComparison.OrdinalIgnoreCase) == true)
            return LaunchTier.ModLauncher;

        // LaunchWrapper era (legacy Forge/LiteLoader): net.minecraft.launchwrapper.Launch
        if (mainClass?.Contains("launchwrapper", StringComparison.OrdinalIgnoreCase) == true)
            return LaunchTier.LaunchWrapper;

        // Plain classpath launch: vanilla MC and knot/fabric loaders (Fabric, Quilt)
        if (mainClass != null)
            return LaunchTier.Vanilla;

        return null;
    }
}
