using ReLib.Meta.Abstractions.Sourcing;

namespace ReLib.Meta.Abstractions.Components;

/// <summary>Extension methods for <see cref="LoaderType"/> to map to meta-launcher UIDs.</summary>
public static class LoaderTypeExtensions
{
    /// <summary>Map a <see cref="LoaderType"/> to its meta component UID.
    /// Returns null for <see cref="LoaderType.Vanilla"/> (no separate loader component).</summary>
    public static string? ToUid(this LoaderType loader) => loader switch
    {
        LoaderType.Forge => "net.minecraftforge",
        LoaderType.NeoForge => "net.neoforged",
        LoaderType.Fabric => "net.fabricmc.fabric-loader",
        LoaderType.Quilt => "org.quiltmc.quilt-loader",
        LoaderType.Vanilla => null,
        _ => throw new ArgumentException($"Unsupported loader: {loader}", nameof(loader)),
    };

    /// <summary>Create a <see cref="MetaComponentRef"/> for the loader component.
    /// Returns null for <see cref="LoaderType.Vanilla"/>.</summary>
    /// <param name="loader">The loader type.</param>
    /// <param name="version">The loader version string.</param>
    public static MetaComponentRef? ToMetaComponentRef(this LoaderType loader, string version)
    {
        var uid = loader.ToUid();
        return uid != null ? new MetaComponentRef { Uid = uid, Version = version } : null;
    }
}
