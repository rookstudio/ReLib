namespace ReLib.Engine.Abstractions.Install;

/// <summary>Byte-level download progress aggregated across all active downloads.</summary>
/// <param name="TotalBytes">Total bytes to download.</param>
/// <param name="ProgressedBytes">Bytes downloaded so far.</param>
/// <remarks>Reports arrive on parallel download workers — any thread-pool thread, several at
/// a time — while downloads are in flight and once more when the install completes. Delivery
/// order is not guaranteed, and <see cref="ProgressedBytes"/> can move backwards when a failed
/// attempt is discarded and retried; <see cref="TotalBytes"/> only ever grows. Treat a report as
/// a snapshot, not as a monotonic counter. <see cref="IProgress{T}.Report"/> implementations
/// must be thread-safe.</remarks>
public sealed record ByteProgress(long TotalBytes, long ProgressedBytes)
{
    /// <summary>Fraction of the download completed (0.0–1.0; 0 when total is unknown).</summary>
    public double Ratio => TotalBytes > 0 ? (double)ProgressedBytes / TotalBytes : 0.0;

    /// <summary>Combine two progress snapshots by summing their byte counters.</summary>
    public static ByteProgress operator +(ByteProgress a, ByteProgress b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return new(a.TotalBytes + b.TotalBytes, a.ProgressedBytes + b.ProgressedBytes);
    }
}
