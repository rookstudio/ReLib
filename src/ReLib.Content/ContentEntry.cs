namespace ReLib.Content;

/// <summary>
/// A file distributed as part of a <see cref="ContentPack"/>. <see cref="Path"/> is
/// relative to the target game directory; <see cref="Sha256"/> is both the integrity
/// check and (for artifacts) the content-addressed cache key.
/// </summary>
/// <param name="Path">Relative target path inside the game directory (e.g. "mods/foo.jar").</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the file's expected content.</param>
/// <param name="Size">Expected file size in bytes.</param>
/// <param name="DownloadUrl">Source URL. Null means the file is expected to already be present.</param>
public abstract record ContentEntry(string Path, string Sha256, long Size, Uri? DownloadUrl);

/// <summary>
/// An immutable binary artifact (a mod JAR, library, resource pack, shader pack): byte-identical
/// everywhere, potentially large, and shared across instances and packs. Artifacts are stored in
/// the content-addressed cache and deduplicated by <see cref="ContentEntry.Sha256"/>.
/// </summary>
/// <param name="Path">Relative target path inside the game directory.</param>
/// <param name="Sha256">Lowercase hex SHA-256 — cache key and integrity check.</param>
/// <param name="Size">Expected file size in bytes.</param>
/// <param name="DownloadUrl">Source URL.</param>
public sealed record Artifact(string Path, string Sha256, long Size, Uri? DownloadUrl)
    : ContentEntry(Path, Sha256, Size, DownloadUrl);

/// <summary>Conflict policy when installing a <see cref="ContentFile"/> into an existing target.</summary>
public enum ContentConflictMode
{
    /// <summary>Leave an existing target file untouched (preserves user edits, e.g. client configs).</summary>
    SkipIfExists,
    /// <summary>Always replace the target file (authoritative distribution, e.g. server build configs).</summary>
    Overwrite,
}

/// <summary>
/// A mutable or small file (a config, script, or options file): instance-specific and often
/// edited by the user, so it is installed directly into the game directory rather than cached.
/// <see cref="ContentEntry.Sha256"/> still records the pack's expected content for integrity checks.
/// </summary>
/// <param name="Path">Relative target path inside the game directory.</param>
/// <param name="Sha256">Lowercase hex SHA-256 of the pack's expected content.</param>
/// <param name="Size">Expected file size in bytes.</param>
/// <param name="DownloadUrl">Source URL.</param>
/// <param name="ConflictMode">How to treat an existing file at the target path.</param>
public sealed record ContentFile(
    string Path, string Sha256, long Size, Uri? DownloadUrl,
    ContentConflictMode ConflictMode = ContentConflictMode.Overwrite)
    : ContentEntry(Path, Sha256, Size, DownloadUrl);
