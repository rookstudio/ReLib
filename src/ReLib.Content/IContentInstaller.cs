namespace ReLib.Content;

/// <summary>
/// Applies a <see cref="ContentPack"/> into a game directory: artifacts are installed from
/// the content-addressed cache, files are installed directly. The caller is responsible for
/// ensuring the base game version is installed first.
/// </summary>
public interface IContentInstaller
{
    /// <summary>Applies the pack into <paramref name="gameDirectory"/>.</summary>
    /// <exception cref="ArgumentException">An entry path is unsafe (absolute, traversal, etc.).</exception>
    /// <exception cref="InvalidDataException">Downloaded bytes do not match the expected SHA-256.</exception>
    Task InstallAsync(
        ContentPack pack,
        string gameDirectory,
        IProgress<ContentInstallProgress>? progress = null,
        CancellationToken ct = default);
}
