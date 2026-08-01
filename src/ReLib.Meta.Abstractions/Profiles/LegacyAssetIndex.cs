namespace ReLib.Meta.Abstractions.Profiles;

/// <summary>Single home for the legacy-asset-index fact: pre-1.6 Minecraft versions use the
/// "legacy"/"pre-1.6" asset index ids, which changes path layout, options.txt handling,
/// and version typing. One module, one test surface — no more re-derivation at call sites.</summary>
public static class LegacyAssetIndex
{
    /// <summary>Whether the asset index is a legacy (pre-1.6) layout index.</summary>
    /// <param name="index">The asset index to test; null is treated as non-legacy.</param>
    public static bool IsLegacy(AssetEntry? index)
        => index?.Id is "legacy" or "pre-1.6";
}
