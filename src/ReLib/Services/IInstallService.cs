using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;
namespace ReLib.Services;

/// <summary>Downloads and extracts game files for a resolved profile.</summary>
interface IInstallService
{
    /// <summary>Download all game files (libraries, assets, client jar, Java runtime)
    /// for a resolved profile. Creates directories, runs the install pipeline,
    /// and reconstructs virtual assets for legacy versions.</summary>
    Task InstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress,
        IProgress<ByteProgress>? byteProgress,
        CancellationToken ct);
}
