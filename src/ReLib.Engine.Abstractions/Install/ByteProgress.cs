namespace ReLib.Engine.Abstractions.Install;

/// <summary>Byte-level download progress aggregated across all active downloads.</summary>
/// <param name="TotalBytes">Total bytes to download.</param>
/// <param name="ProgressedBytes">Bytes downloaded so far.</param>
public sealed record ByteProgress(long TotalBytes, long ProgressedBytes)
{
    /// <summary>Fraction of the download completed (0.0–1.0; 0 when total is unknown).</summary>
    public double Ratio => TotalBytes > 0 ? (double)ProgressedBytes / TotalBytes : 0.0;

    /// <summary>Combine two progress snapshots by summing their byte counters.</summary>
    public static ByteProgress operator +(ByteProgress a, ByteProgress b) =>
        new(a.TotalBytes + b.TotalBytes, a.ProgressedBytes + b.ProgressedBytes);
}
