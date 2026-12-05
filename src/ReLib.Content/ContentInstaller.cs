namespace ReLib.Content;

/// <summary>
/// Default <see cref="IContentInstaller"/>. Applies artifacts from the content-addressed
/// cache (copying the cached file into the target when absent or changed) and files
/// directly (download → verify → publish into place, honoring the entry's conflict mode).
/// </summary>
public sealed class ContentInstaller : IContentInstaller, IDisposable
{
    private readonly ContentCache _cache;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    /// <param name="cache">The content-addressed cache used for artifacts.</param>
    /// <param name="http">HTTP client used for direct file downloads; omitted to let the installer own one.</param>
    public ContentInstaller(ContentCache cache, HttpClient? http = null)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _ownsHttp = http is null;
        _http = http ?? new HttpClient();
    }

    /// <inheritdoc />
    public async Task InstallAsync(
        ContentPack pack,
        string gameDirectory,
        IProgress<ContentInstallProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(gameDirectory);

        var entries = pack.Artifacts.Cast<ContentEntry>().Concat(pack.Files).ToList();
        var total = entries.Count;
        var completed = 0;
        long bytes = 0;

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ContentInstallProgress(entry.Path, completed, total, bytes));

            var target = ContentPath.ResolveTarget(gameDirectory, entry.Path);

            switch (entry)
            {
                case Artifact artifact:
                    await InstallArtifactAsync(artifact, target, ct).ConfigureAwait(false);
                    break;
                case ContentFile file:
                    await InstallFileAsync(file, target, ct).ConfigureAwait(false);
                    break;
            }

            bytes += entry.Size;
            completed++;
            progress?.Report(new ContentInstallProgress(null, completed, total, bytes));
        }
    }

    /// <summary>Release the HTTP client when this installer created it.</summary>
    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    private async Task InstallArtifactAsync(Artifact artifact, string target, CancellationToken ct)
    {
        // An already-matching target is left alone (idempotent re-install).
        if (await ContentCache.MatchesAsync(target, artifact.Sha256, ct).ConfigureAwait(false))
            return;

        var cached = await _cache.GetAsync(artifact, ct).ConfigureAwait(false);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(cached, target, overwrite: true);
    }

    private async Task InstallFileAsync(ContentFile file, string target, CancellationToken ct)
    {
        if (file.ConflictMode == ContentConflictMode.SkipIfExists && File.Exists(target))
            return; // preserve user edits

        if (file.DownloadUrl is null)
            throw new InvalidOperationException($"Content file '{file.Path}' has no download source.");

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var tmpPath = target + $".download.{Guid.NewGuid():N}";
        try
        {
            using (var response = await _http.GetAsync(
                file.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                // The HTTP content stream is the one disposal here that can do real work
                // (draining the rest of the response), so it stays asynchronous; the file
                // stream is synchronous under the hood, and `using` says so honestly.
                var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    using var tmp = File.Create(tmpPath);
                    await stream.CopyToAsync(tmp, ct).ConfigureAwait(false);
                }
            }

            if (!await ContentCache.MatchesAsync(tmpPath, file.Sha256, ct).ConfigureAwait(false))
                throw new InvalidDataException($"SHA-256 mismatch for '{file.Path}': expected {file.Sha256}.");

            File.Move(tmpPath, target, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (IOException) { }
        }
    }
}
