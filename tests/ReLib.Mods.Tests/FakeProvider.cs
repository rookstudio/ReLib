using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;

namespace ReLib.Mods.Tests;

internal sealed class FakeProvider : IModProvider
{
    public ModSource Source => ModSource.CurseForge;

    /// <summary>Optional canned result for <see cref="GetLatestVersionAsync"/>; null by default.</summary>
    public Mod? LatestVersion { get; set; }

    public Task<IReadOnlyList<ModSearchResult>> SearchAsync(string query, int limit, int offset, string? mcVersion, string? loader, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<ModSearchResult>>([]);

    public Task<IReadOnlyList<ModVersionCandidate>> GetVersionsAsync(string projectId, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<ModVersionCandidate>>([]);

    public Task<Mod?> GetLatestVersionAsync(string projectId, string mcVersion, string? loader, CancellationToken ct)
        => Task.FromResult(LatestVersion);

    public Task<Mod?> GetFileAsync(string projectId, string fileId, CancellationToken ct)
        => Task.FromResult<Mod?>(null);

    public Task<Stream> OpenDownloadStreamAsync(Mod mod, CancellationToken ct)
        => Task.FromResult<Stream>(new MemoryStream());

    public Task<bool?> CheckForUpdateAsync(Mod mod, CancellationToken ct)
        => Task.FromResult<bool?>(false);
}
