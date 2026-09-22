namespace ReLib.Engine.Abstractions.Install;

/// <summary>File-level download progress.</summary>
/// <remarks>Reports arrive on parallel download workers — any thread-pool thread, potentially
/// several concurrently and not necessarily in order. <see cref="IProgress{T}.Report"/>
/// implementations must be thread-safe.</remarks>
public sealed record FileProgress(int TotalFiles, int CompletedFiles, string? CurrentFileName);
