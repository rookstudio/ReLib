namespace ReLib.Mods.Import.Importers;

/// <summary>Resolves one CurseForge pack file — a <c>projectID</c>/<c>fileID</c> pair the manifest
/// names but does not describe — into the exact download a launcher can plan. This is the only
/// network seam a CurseForge pack inspection has; a test substitutes a canned answer and a
/// deployment backs it with the keyed CurseForge API (for example through
/// <c>CurseForgeModProvider.GetFileMetadataAsync</c>).</summary>
public interface ICurseForgeFileResolver
{
    /// <summary>Resolves one file, or returns null when CurseForge withholds its download URL
    /// because the author opted out of third-party distribution.</summary>
    /// <param name="projectId">The manifest's <c>projectID</c>.</param>
    /// <param name="fileId">The manifest's <c>fileID</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<CurseForgeResolvedFile?> ResolveAsync(
        int projectId, int fileId, CancellationToken ct = default);
}

/// <summary>A CurseForge file resolved to everything a pack plan needs: a credential-free HTTPS
/// URL, the published digests, the exact byte length, the published file name and the owning
/// project's class id. The inspector validates every field before it becomes a plan step.</summary>
public sealed record CurseForgeResolvedFile
{
    /// <summary>The published file name, used as the download's leaf and install target.</summary>
    public required string FileName { get; init; }

    /// <summary>The credential-free HTTPS download URL.</summary>
    public required string DownloadUrl { get; init; }

    /// <summary>Published digests keyed by algorithm (<c>sha1</c>/<c>sha256</c>/<c>sha512</c>).</summary>
    public required IReadOnlyDictionary<string, string> Hashes { get; init; }

    /// <summary>The exact byte length the download is bounded to.</summary>
    public required long ExactSize { get; init; }

    /// <summary>The owning project's CurseForge class id (6 mod, 12 resource pack, 6552 shader
    /// pack), or null when unknown; it decides the install directory.</summary>
    public int? ClassId { get; init; }
}
