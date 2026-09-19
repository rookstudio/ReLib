namespace ReLib.Meta.Abstractions.Libraries;

/// <summary>Mojang's asset object store: assets are addressed by the SHA-1 of their content, under a
/// two-hex-digit fan-out prefix, on one well-known host the asset index never spells out. Shared by
/// the engine's installer and by every consumer that fetches assets itself, so "where an asset
/// object lives" is one decision across the library rather than a constant copied per consumer.</summary>
public static class MinecraftAssetStore
{
    /// <summary>The asset object store host. The asset index lists object hashes, not URLs, so the
    /// base is implicit and every consumer would otherwise hard-code it.</summary>
    public const string BaseUrl = "https://resources.download.minecraft.net/";

    /// <summary>The URL of the asset object named by <paramref name="hash"/>: the base host, the
    /// object's own two-hex-digit prefix, then the full hash.</summary>
    /// <param name="hash">The asset object's lower-case SHA-1 hex digest (at least two chars).</param>
    public static string ObjectUrl(string hash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        if (hash.Length < 2)
            throw new ArgumentException("An asset object hash needs at least two characters.", nameof(hash));
        return $"{BaseUrl}{hash[..2]}/{hash}";
    }
}
