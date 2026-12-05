using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text;
using ReLib.Mods.Abstractions;

namespace ReLib.Mods.Import;

/// <summary>
/// The pack-extraction core: every piece of cross-cutting plumbing that modpack
/// importers share — file download with retry, slugification, zip-slip-guarded
/// extraction of override and content directories, and hashing. Importers parse
/// one manifest format each; all extraction behavior lives here, once.
/// </summary>
public sealed class PackExtractionCore
{
    private readonly HttpClient _http;
    private readonly int _maxRetries;

    /// <summary>Create a pack-extraction core.</summary>
    /// <param name="http">HttpClient for file downloads.</param>
    /// <param name="maxRetries">Retry count for transient download failures (429, 5xx, timeouts, connection errors).</param>
    public PackExtractionCore(HttpClient http, int maxRetries = 3)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _maxRetries = maxRetries;
    }

    // ── Download ────────────────────────────────────────────────

    /// <summary>Download a URL to a file with retry on transient failures.
    /// Throws <see cref="ModpackImportException"/> when the download fails.</summary>
    public async Task DownloadFileAsync(string url, string targetPath, CancellationToken ct = default)
    {
        Exception? lastFailure = null;
        var attempt = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);

                var status = (int)response.StatusCode;
                if (status is >= 200 and < 300)
                {
                    var dir = Path.GetDirectoryName(targetPath);
                    if (dir != null) Directory.CreateDirectory(dir);

                    // Atomic write: a failed or partial download must never leave a file
                    // at targetPath that a later "already exists" check treats as complete.
                    var tmpPath = targetPath + ".tmp";
                    try
                    {
                        var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                        await using (stream.ConfigureAwait(false))
                        {
                            var file = File.Create(tmpPath);
                            await using (file.ConfigureAwait(false))
                            {
                                await stream.CopyToAsync(file, ct).ConfigureAwait(false);
                            }

                            // The rename happens only after the write handle is closed: Windows
                            // refuses to move a file that is still open for writing.
                            File.Move(tmpPath, targetPath, overwrite: true);
                        }
                    }
                    catch
                    {
                        try { File.Delete(tmpPath); } catch { /* best effort */ }
                        throw;
                    }
                    return;
                }

                var failure = new ModpackImportException(targetPath, $"HTTP {status} downloading '{url}'");
                if (status is >= 400 and < 500 and not 429)
                    throw failure; // Permanent client error — fail fast

                lastFailure = failure; // Transient (429, 5xx) — retry
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lastFailure = new ModpackImportException(targetPath, $"Timed out downloading '{url}'");
            }
            catch (HttpRequestException ex)
            {
                lastFailure = new ModpackImportException(targetPath, $"Downloading '{url}': {ex.Message}", ex);
            }

            attempt++;
            if (attempt >= _maxRetries)
                throw lastFailure ?? new ModpackImportException(targetPath, $"Downloading '{url}'");

            await Task.Delay(BackoffDelay(attempt), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Download from a list of mirror URLs, trying each in order until one succeeds.
    /// Throws <see cref="ModpackImportException"/> when every mirror fails.</summary>
    public async Task DownloadWithMirrorsAsync(
        IReadOnlyList<string> urls, string targetPath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(urls);

        foreach (var url in urls)
        {
            try
            {
                await DownloadFileAsync(url, targetPath, ct).ConfigureAwait(false);
                return;
            }
            catch (ModpackImportException)
            {
                // Try the next mirror
            }
        }

        throw new ModpackImportException(targetPath, $"All {urls.Count} download sources failed.");
    }

    // ── Zip extraction (zip-slip guarded) ──────────────────────

    /// <summary>Extract the <c>overrides/</c> directory of a pack ZIP into the instance
    /// directory (overriding the game's own files). Returns the extracted target paths;
    /// entries resolving outside the instance directory are skipped and reported to
    /// <paramref name="warnings"/>.</summary>
    public List<string> ExtractOverrides(
        string packPath, string instancePath, List<string>? warnings = null, CancellationToken ct = default)
        => ExtractEntries(packPath, instancePath, warnings,
            include: name => name.StartsWith("overrides/", StringComparison.OrdinalIgnoreCase),
            relative: name => name["overrides/".Length..],
            ct: ct);

    /// <summary>Extract the known content directories (mods/, config/, …) from a pack ZIP
    /// into the instance directory. When <paramref name="contentRoot"/> is set (e.g.
    /// <c>"minecraft/"</c> for MultiMC/Prism packs), only entries under that root are
    /// considered and its prefix is stripped from target paths. Returns the extracted
    /// target paths; entries resolving outside the instance directory are skipped and
    /// reported to <paramref name="warnings"/>.</summary>
    public List<string> ExtractRootDirectories(
        string packPath, string instanceDir, IReadOnlyList<string> dirs,
        List<string>? warnings = null, string? contentRoot = null, CancellationToken ct = default)
        => ExtractEntries(packPath, instanceDir, warnings,
            include: name => StripRoot(name, contentRoot) is { } rel
                             && dirs.Any(d => rel.StartsWith(d + "/", StringComparison.OrdinalIgnoreCase)),
            relative: name => StripRoot(name, contentRoot) ?? name,
            ct: ct);

    /// <summary>Extract the whole content root of a MultiMC/Prism pack into the instance
    /// directory — its <c>minecraft/</c> folder <em>is</em> the whole game directory (mods,
    /// config, resource packs, shaders, but also settings like options.txt / servers.dat /
    /// saves / world maps). Only the transient top-level directories in
    /// <paramref name="excludedTopLevelDirs"/> are skipped (logs, crash-reports, screenshots,
    /// .mixin.out). Returns the extracted target paths.</summary>
    public List<string> ExtractRootContent(
        string packPath, string instanceDir, IReadOnlyCollection<string> excludedTopLevelDirs,
        List<string>? warnings = null, string? contentRoot = null, CancellationToken ct = default)
        => ExtractEntries(packPath, instanceDir, warnings,
            include: name => StripRoot(name, contentRoot) is { Length: > 0 } rel
                             && !excludedTopLevelDirs.Contains(rel.Split('/', 2)[0]),
            relative: name => StripRoot(name, contentRoot) ?? name,
            ct: ct);

    /// <summary>Returns <paramref name="name"/> with <paramref name="contentRoot"/> stripped
    /// when it sits under it (case-insensitive), else null — entries outside the content root
    /// are never extracted when a root is declared.</summary>
    private static string? StripRoot(string name, string? contentRoot)
        => contentRoot == null
            ? name
            : name.StartsWith(contentRoot, StringComparison.OrdinalIgnoreCase)
                ? name[contentRoot.Length..]
                : null;

    private static List<string> ExtractEntries(
        string packPath, string instancePath, List<string>? warnings,
        Func<string, bool> include, Func<string, string> relative, CancellationToken ct)
    {
        var extracted = new List<string>();
        var fullBase = Path.GetFullPath(instancePath) + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(packPath);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (!include(entry.FullName))
                continue;

            var relativePath = relative(entry.FullName);
            if (string.IsNullOrEmpty(relativePath))
                continue;

            var targetPath = Path.Combine(instancePath, relativePath);
            var fullTarget = Path.GetFullPath(targetPath);

            // Zip-slip guard: resolved path must stay under the instance directory
            if (!fullTarget.StartsWith(fullBase, StringComparison.Ordinal))
            {
                warnings?.Add($"Skipped '{entry.FullName}': resolves outside the instance directory.");
                continue;
            }

            if (entry.Name.Length == 0)
            {
                Directory.CreateDirectory(fullTarget);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullTarget)!);
                entry.ExtractToFile(fullTarget, overwrite: true);
                extracted.Add(targetPath);
            }
        }

        return extracted;
    }

    // ── Naming and hashing ─────────────────────────────────────

    /// <summary>Filesystem-safe slug from a pack name: keeps letters, digits, <c>-</c> and
    /// <c>_</c>, maps spaces and dots to a single separator, trims separators, and falls
    /// back to a short random id when nothing remains (e.g. non-Latin names).</summary>
    public static string Slugify(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var builder = new StringBuilder(name.Length);
        var pendingSeparator = false;

        foreach (var ch in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
            {
                if (pendingSeparator && builder.Length > 0)
                    builder.Append('-');
                pendingSeparator = false;
                builder.Append(ch);
            }
            else if (ch is ' ' or '.')
            {
                pendingSeparator = true;
            }
        }

        var slug = builder.ToString().Trim('-', '_');
        return slug.Length > 0 ? slug : Guid.NewGuid().ToString("N")[..8];
    }

    /// <summary>SHA-1 of a file, lowercase hex.</summary>
    public static async Task<string> ComputeSha1Async(string path, CancellationToken ct = default)
    {
        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            var hash = await System.Security.Cryptography.SHA1
                .HashDataAsync(stream, ct).ConfigureAwait(false);
            return Convert.ToHexStringLower(hash);
        }
    }

    [SuppressMessage("Security", "CA5394:Do not use insecure randomness",
        Justification = "Retry jitter, not a security decision: the value only spreads concurrent " +
                        "retries in time and never reaches a token, key, nonce or file name.")]
    private static int BackoffDelay(int attempt)
        => Math.Min(1000 * (1 << (attempt - 1)), 30_000) + Random.Shared.Next(0, 1000);
}
