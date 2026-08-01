namespace ReLib.Meta.Abstractions.Profiles;

/// <summary>Asset index for game resources (derived from meta-launcher assetIndex field).</summary>
public sealed record AssetEntry
{
    /// <summary>Asset index identifier (e.g. "1.7.10", "12", "32").</summary>
    public required string Id { get; init; }

    /// <summary>SHA-1 hash of the asset index file.</summary>
    public required string Sha1 { get; init; }

    /// <summary>Size of the asset index file in bytes.</summary>
    public required long Size { get; init; }

    /// <summary>Sum of all individual asset file sizes.</summary>
    public required long TotalSize { get; init; }

    /// <summary>URL to download the asset index JSON.</summary>
    public required string Url { get; init; }
}
