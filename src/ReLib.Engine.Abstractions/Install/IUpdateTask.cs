namespace ReLib.Engine.Abstractions.Install;

/// <summary>Post-download processing step executed after a file is written to disk.</summary>
public interface IUpdateTask
{
    /// <summary>Execute the post-processing step on the downloaded file.</summary>
    Task ExecuteAsync(string filePath, CancellationToken ct);
}
