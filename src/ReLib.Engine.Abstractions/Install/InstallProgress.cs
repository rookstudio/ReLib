namespace ReLib.Engine.Abstractions.Install;

/// <summary>High-level install progress: one phase with a completed/total count.</summary>
/// <param name="Phase">Install phase: "libraries", "client.jar", or "assets".</param>
/// <param name="Current">Completed items in this phase.</param>
/// <param name="Total">Total items in this phase.</param>
/// <param name="ItemName">Current item name, if any.</param>
public sealed record InstallProgress(
    string Phase,
    int Current,
    int Total,
    string? ItemName = null);
