namespace ReLib.Content;

/// <summary>Progress reported while applying a <see cref="ContentPack"/>.</summary>
/// <param name="CurrentFileName">The entry currently being processed, or null when idle.</param>
/// <param name="CompletedFiles">Number of entries fully installed.</param>
/// <param name="TotalFiles">Total number of entries in the pack.</param>
/// <param name="BytesDownloaded">Cumulative bytes downloaded so far.</param>
public sealed record ContentInstallProgress(
    string? CurrentFileName,
    int CompletedFiles,
    int TotalFiles,
    long BytesDownloaded);
