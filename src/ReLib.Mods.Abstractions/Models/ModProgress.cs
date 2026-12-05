namespace ReLib.Mods.Abstractions.Models;

/// <summary>Progress information for a single file download.</summary>
public sealed record FileProgress
{
    /// <summary>Name of the file being downloaded.</summary>
    public required string FileName { get; init; }

    /// <summary>Bytes transferred so far.</summary>
    public long BytesDownloaded { get; init; }

    /// <summary>Total bytes to download. -1 if unknown (e.g. chunked transfer).</summary>
    public long TotalBytes { get; init; }

    /// <summary>Computed percentage complete (0.0–100.0). Returns 0 when TotalBytes is unknown.</summary>
    public double Percent => TotalBytes > 0 ? (double)BytesDownloaded / TotalBytes * 100 : 0;
}

/// <summary>Aggregated byte-level progress across all active downloads.</summary>
public sealed record ByteProgress
{
    /// <summary>Total bytes downloaded across all files.</summary>
    public long BytesDownloaded { get; init; }

    /// <summary>Total bytes across all files to download. -1 if unknown.</summary>
    public long TotalBytes { get; init; }
}
