namespace ReLib.Meta.Abstractions.Profiles;

/// <summary>Where a version's asset objects have to end up on disk for the game to find them.
/// Minecraft has used three layouts, and the asset index announces which one applies.</summary>
public enum AssetLayout
{
    /// <summary>1.7.10 and later. The client reads the hash-based <c>objects/</c> tree directly,
    /// given <c>--assetsDir &lt;assets&gt;</c> and <c>--assetIndex &lt;id&gt;</c>. Nothing to copy.</summary>
    Hashed,

    /// <summary>1.6 through 1.7.2 — asset index <c>legacy</c>, flagged <c>"virtual": true</c>.
    /// The client has no notion of the hash tree, so every object has to be materialised under its
    /// original name in <c>assets/virtual/&lt;index-id&gt;/</c>, which is then passed as
    /// <c>--assetsDir</c>.</summary>
    Virtual,

    /// <summary>1.5.2 and earlier — asset index <c>pre-1.6</c>, flagged
    /// <c>"map_to_resources": true</c>. These clients look for <c>resources/</c> inside the game
    /// directory, so the objects have to be materialised there.</summary>
    MapToResources,
}

/// <summary>Single home for the legacy-asset-index fact: pre-1.8 Minecraft versions use the
/// "legacy"/"pre-1.6" asset index ids, which changes the on-disk asset layout, options.txt
/// handling, and version typing. One module, one test surface — no more re-derivation at call
/// sites.</summary>
public static class LegacyAssetIndex
{
    /// <summary>Whether the asset index is a legacy (pre-1.8) layout index — either of the two
    /// legacy layouts, as opposed to the modern hash-based one.</summary>
    /// <param name="index">The asset index to test; null is treated as non-legacy.</param>
    public static bool IsLegacy(AssetEntry? index)
        => LayoutFor(index) != AssetLayout.Hashed;

    /// <summary>The on-disk asset layout an index implies, derived from its id.</summary>
    /// <param name="index">The asset index; null is treated as the modern layout.</param>
    public static AssetLayout LayoutFor(AssetEntry? index)
        => LayoutForId(index?.Id);

    /// <summary>The on-disk asset layout an index id implies. Mojang has only ever shipped the two
    /// legacy ids below, and both carry the matching flag in the index body — so the id alone is a
    /// reliable answer when the index file itself is not available to read.</summary>
    /// <param name="assetIndexId">The asset index id, e.g. <c>"legacy"</c> or <c>"1.20.1"</c>.</param>
    public static AssetLayout LayoutForId(string? assetIndexId) => assetIndexId switch
    {
        "legacy" => AssetLayout.Virtual,
        "pre-1.6" => AssetLayout.MapToResources,
        _ => AssetLayout.Hashed,
    };
}
