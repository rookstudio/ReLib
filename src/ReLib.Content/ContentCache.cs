using System.Security.Cryptography;

namespace ReLib.Content;

/// <summary>
/// Content-addressed cache for <see cref="Artifact"/> files. Each artifact is stored once
/// at <c>{root}/{sha256[0..2]}/{sha256}</c> and shared by every pack/instance that references
/// the same bytes. Downloads are atomic: a temp file is verified against the expected
/// SHA-256 before being moved into the cache, so a corrupt or partial file is never cached.
/// The cache manages artifacts only — <see cref="ContentFile"/>s are installed directly.
/// </summary>
public sealed class ContentCache : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    /// <summary>Root of the cache directory (e.g. <c>cache/content</c>).</summary>
    public string RootDir { get; }

    /// <param name="rootDir">Cache root; created on demand.</param>
    /// <param name="http">HTTP client used for downloads. Omit to let the cache own one.</param>
    public ContentCache(string rootDir, HttpClient? http = null)
    {
        RootDir = rootDir ?? throw new ArgumentNullException(nameof(rootDir));
        _ownsHttp = http is null;
        _http = http ?? new HttpClient();
    }

    /// <summary>Returns the cached file path for the artifact, downloading and verifying it
    /// into the cache first if it is not already present.</summary>
    /// <exception cref="InvalidOperationException">The artifact has no download source and is not cached.</exception>
    /// <exception cref="InvalidDataException">Downloaded bytes do not match the expected SHA-256.</exception>
    public async Task<string> GetAsync(Artifact artifact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (!IsHexSha256(artifact.Sha256))
            throw new ArgumentException($"Artifact '{artifact.Path}' has a malformed SHA-256.", nameof(artifact));

        var path = CachePath(artifact.Sha256);
        if (File.Exists(path))
        {
            // The path is content-addressed, but a crash, a bad disk or an interrupted GC can
            // still leave bytes that do not hash to their name. Reusing them would poison every
            // pack that references this artifact, so verify before returning a cache hit.
            if (await MatchesAsync(path, artifact.Sha256, ct).ConfigureAwait(false))
                return path;

            try { File.Delete(path); }
            catch (IOException) { /* fall through to the download; the overwrite move may still work */ }
            catch (UnauthorizedAccessException) { /* same */ }
        }

        if (artifact.DownloadUrl is null)
            throw new InvalidOperationException(
                $"Artifact '{artifact.Path}' is not cached and has no download source.");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Download to a temp file, verify, then move into the cache atomically.
        var tmpPath = path + $".download.{Guid.NewGuid():N}";
        try
        {
            using (var response = await _http.GetAsync(
                artifact.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                // The HTTP content stream is the one disposal here that can do real work
                // (draining the rest of the response), so it stays asynchronous; the file
                // stream is synchronous under the hood, and `using` says so honestly.
                var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    using var file = File.Create(tmpPath);
                    await stream.CopyToAsync(file, ct).ConfigureAwait(false);
                }
            }

            if (!await MatchesAsync(tmpPath, artifact.Sha256, ct).ConfigureAwait(false))
                throw new InvalidDataException(
                    $"SHA-256 mismatch for '{artifact.Path}': expected {artifact.Sha256}.");

            File.Move(tmpPath, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (IOException) { }
        }

        return path;
    }

    /// <summary>Computes the SHA-256 of a file and compares it to the expected hash.</summary>
    public static async Task<bool> MatchesAsync(string filePath, string expectedSha256, CancellationToken ct = default)
    {
        if (!File.Exists(filePath)) return false;
        using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash) == expectedSha256;
    }

    /// <summary>Removes a cached artifact by its SHA-256 (for garbage collection of unreferenced entries).</summary>
    public bool Remove(string sha256)
    {
        if (!IsHexSha256(sha256)) return false;
        var path = CachePath(sha256);
        if (!File.Exists(path)) return false;
        try { File.Delete(path); return true; }
        catch (IOException) { return false; }
    }

    /// <summary>Release the HTTP client when this cache created it.</summary>
    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    /// <summary>Lists the SHA-256 keys currently present in the cache.</summary>
    public IEnumerable<string> ListShas()
    {
        if (!Directory.Exists(RootDir)) return [];
        return Directory.EnumerateFiles(RootDir, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Where(name => name is not null && IsHexSha256(name))
            .Select(name => name!)
            .Distinct();
    }

    private string CachePath(string sha256) => Path.Combine(RootDir, sha256[..2], sha256);

    private static bool IsHexSha256(string? value) =>
        value is { Length: 64 } && value.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
}
