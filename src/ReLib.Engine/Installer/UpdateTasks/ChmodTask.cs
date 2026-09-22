using ReLib.Engine.Abstractions.Install;
namespace ReLib.Engine.Installer.UpdateTasks;

/// <summary>Sets Unix file permissions on a downloaded file. No-op on Windows.</summary>
internal sealed class ChmodTask : IUpdateTask
{
    private readonly int _mode;

    /// <param name="mode">Unix permission bits (e.g. 0x1ED = 755).</param>
    public ChmodTask(int mode) => _mode = mode;

    /// <summary>Apply the permission bits; no-op on Windows.</summary>
    public Task ExecuteAsync(string filePath, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(filePath, (UnixFileMode)_mode);
        }

        return Task.CompletedTask;
    }
}
