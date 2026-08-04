namespace ReLib.Content;

/// <summary>
/// A content pack: files to apply on top of a base game version. The launcher/engine that
/// owns the pack is responsible for ensuring the base version is installed first — the
/// installer itself does not install Minecraft.
/// </summary>
/// <param name="BaseVersion">The Minecraft/loader version this pack is built for (informational;
/// the caller gates on it, the installer does not).</param>
/// <param name="Artifacts">Immutable binary artifacts, installed via the content-addressed cache.</param>
/// <param name="Files">Mutable/small files, installed directly into the game directory.</param>
public sealed record ContentPack(
    string BaseVersion,
    IReadOnlyList<Artifact> Artifacts,
    IReadOnlyList<ContentFile> Files);
