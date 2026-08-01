namespace ReLib.Engine.Abstractions.Install;

/// <summary>File-level download progress.</summary>
public sealed record FileProgress(int TotalFiles, int CompletedFiles, string? CurrentFileName);
