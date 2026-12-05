using System.Text.Json;
using ReLib.Engine;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Installer;

/// <summary>Decides where a version's assets live on disk.
///
/// <para>The asset index announces its layout with a top-level <c>"virtual"</c> or
/// <c>"map_to_resources"</c> flag; when the index file is not on disk yet, the index id gives the
/// same answer (see <see cref="LegacyAssetIndex.LayoutForId"/>). Both the materialisation pass and
/// the <c>${assets_root}</c>/<c>${game_assets}</c> placeholder go through here, so the directory the
/// files are written to and the directory handed to the game can never disagree.</para></summary>
internal static class AssetLayoutResolver
{
    /// <summary>The layout for an index, preferring the flags in the index file and falling back to
    /// the index id when the file is missing or unreadable.</summary>
    public static AssetLayout Resolve(string assetsDir, string? assetIndexId)
    {
        var fromFlags = TryReadFlags(IndexPath(assetsDir, assetIndexId));
        return fromFlags ?? LegacyAssetIndex.LayoutForId(assetIndexId);
    }

    /// <summary>The directory the game must be pointed at for this layout — the value behind
    /// <c>--assetsDir</c>.</summary>
    public static string AssetsRootFor(
        AssetLayout layout, string assetsDir, string gameDir, string? assetIndexId) => layout switch
        {
            // Keyed by index id, not by version: the object list is a pure function of the index, so
            // every version sharing an index shares one materialised tree instead of copying ~1100
            // files per version.
            AssetLayout.Virtual => SafePath.ResolveWithinRoot(
                assetsDir, Path.Combine("virtual", assetIndexId ?? "legacy")),
            AssetLayout.MapToResources => Path.Combine(gameDir, "resources"),
            _ => assetsDir,
        };

    /// <summary>Path of the cached asset index JSON, or null when there is no id to name it with.</summary>
    public static string? IndexPath(string assetsDir, string? assetIndexId)
        => string.IsNullOrEmpty(assetIndexId)
            ? null
            : SafePath.ResolveWithinRoot(assetsDir, Path.Combine("indexes", $"{assetIndexId}.json"));

    /// <summary>Read just the two layout flags out of an asset index, or null when the file cannot
    /// be read — a missing or half-written index is a reason to fall back to the id, not to fail.</summary>
    private static AssetLayout? TryReadFlags(string? indexPath)
    {
        if (indexPath == null || !File.Exists(indexPath))
            return null;

        try
        {
            using var stream = File.OpenRead(indexPath);
            using var doc = JsonDocument.Parse(stream);

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            if (IsFlagSet(doc.RootElement, "map_to_resources"))
                return AssetLayout.MapToResources;
            if (IsFlagSet(doc.RootElement, "virtual"))
                return AssetLayout.Virtual;

            return AssetLayout.Hashed;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsFlagSet(JsonElement root, string name)
        => root.TryGetProperty(name, out var flag) && flag.ValueKind == JsonValueKind.True;
}
