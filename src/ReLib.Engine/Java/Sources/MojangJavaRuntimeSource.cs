using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java;
using ReLib.Engine.Installer;
namespace ReLib.Engine.Java.Sources;

/// <summary>Downloads Java runtimes from Mojang's official manifest.
/// Uses the per-file manifest format with SHA-1 verification via the <see cref="IGameInstaller"/>
/// download pipeline.</summary>
public sealed class MojangJavaRuntimeSource : IJavaRuntimeSource
{
    private readonly HttpClient _http;
    private readonly IGameInstaller _fileInstaller;
    private readonly IJavaRuntimeManifestResolver _manifestResolver;

    /// <param name="http">HttpClient used for manifest and file requests.</param>
    /// <param name="fileInstaller">Install pipeline used to download and verify runtime files.</param>
    /// <param name="manifestResolver">Manifest resolver; defaults to a fresh Mojang resolver.</param>
    public MojangJavaRuntimeSource(
        HttpClient http,
        IGameInstaller fileInstaller,
        IJavaRuntimeManifestResolver? manifestResolver = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _fileInstaller = fileInstaller ?? throw new ArgumentNullException(nameof(fileInstaller));
        _manifestResolver = manifestResolver ?? new JavaRuntimeManifestResolver(http);
    }

    /// <summary>Install a Mojang runtime for the requirement; null when unavailable.</summary>
    public async Task<string?> TryInstallAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default)
    {
        var componentName = requirement.ComponentName ?? "jre-legacy";

        JavaRuntimeInfo? javaInfo;
        try
        {
            javaInfo = await _manifestResolver.FindComponentAsync(componentName, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }

        if (javaInfo?.ManifestUrl == null)
            return null;

        try
        {
            var files = await GameFileExtractor.ExtractJavaRuntimeAsync(
                _manifestResolver, javaInfo, paths, ct).ConfigureAwait(false);

            var fileList = files.ToList();
            if (fileList.Count == 0)
                return null;

            await _fileInstaller.InstallAsync(fileList, fileProgress, byteProgress, ct)
                .ConfigureAwait(false);

            var runtimeDir = paths.GetRuntimePath();
            return JavaBinaryFinder.FindInDirectory(runtimeDir);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return null;
        }
    }
}
