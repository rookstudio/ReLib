using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Abstractions.Providers;

/// <summary>
/// The provider core: every piece of cross-cutting plumbing that mod distribution providers
/// share — API calls with retry and the configured timeout, downloads with retry, the search
/// cache, and version filtering. Adapters (Modrinth, CurseForge) contribute only endpoints,
/// JSON mapping, and DTO mapping; all behavior lives here, once.
/// </summary>
public sealed class ModProviderCore
{
    private readonly HttpClient _http;
    private readonly ReLibModsConfig _config;
    private readonly ModSource _source;
    private readonly SearchCache? _cache;
    private readonly string? _requestUserAgent;
    private readonly Action<HttpRequestMessage>? _configureApiRequest;

    /// <param name="http">HttpClient used for all provider API calls and downloads.</param>
    /// <param name="config">Mods configuration.</param>
    /// <param name="source">The provider source this core serves.</param>
    /// <param name="configureApiRequest">Optional per-request configuration for API calls (for
    /// example an API key that must not become a default header on a shared client). Downloads are
    /// deliberately not configured: a credential for an API host must never ride a CDN request.</param>
    public ModProviderCore(
        HttpClient http,
        ReLibModsConfig config,
        ModSource source,
        Action<HttpRequestMessage>? configureApiRequest = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _source = source;
        _configureApiRequest = configureApiRequest;
        // Never mutate a caller-owned HttpClient's default headers. If the client already
        // identifies itself, keep that identity; otherwise add the configured one per request.
        _requestUserAgent = http.DefaultRequestHeaders.UserAgent.Count == 0
            ? config.UserAgent
            : null;
        if (config.EnableSearchCache)
            _cache = new SearchCache(config.SearchCacheTtlSeconds);
    }

    /// <summary>GET a URL with retry on transient failures and the configured API timeout.
    /// Throws <see cref="ModProviderException"/> on permanent errors.</summary>
    public async Task<T?> GetJsonAsync<T>(
        string url, JsonSerializerOptions jsonOptions, CancellationToken ct = default)
        where T : class
    {
        using var response = await SendWithRetryAsync(
            () => ConfigureApiRequest(new HttpRequestMessage(HttpMethod.Get, url)),
            _config.ApiTimeoutSeconds,
            ct).ConfigureAwait(false);

        // Disposing the response releases the connection; without it every successful API
        // call leaks an HttpResponseMessage until finalization.
        var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonSerializer.DeserializeAsync<T>(stream, jsonOptions, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Search with input validation, result caching (TTL), and retry on the API call.
    /// The adapter supplies the fetch delegate — endpoint plus JSON mapping.</summary>
    public async Task<IReadOnlyList<ModSearchResult>> SearchCachedAsync(
        string query,
        int limit,
        int offset,
        string? mcVersion,
        string? loader,
        Func<CancellationToken, Task<IReadOnlyList<ModSearchResult>>> fetch,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(fetch);

        if (string.IsNullOrWhiteSpace(query))
            return [];

        limit = Math.Clamp(limit, 1, 100);
        var cacheKey = $"search:{query}:{limit}:{offset}:{mcVersion ?? ""}:{loader ?? ""}";

        if (_cache?.TryGet(cacheKey, out var cached) == true)
            return cached;

        var results = await fetch(ct).ConfigureAwait(false);
        _cache?.Set(cacheKey, results);
        return results;
    }

    /// <summary>Open a read stream for a mod file download with retry on transient failures
    /// (429, 5xx, timeout, connection errors) and the configured download timeout.
    /// Throws <see cref="ModNotFoundException"/> / <see cref="ModDownloadException"/>.</summary>
    public async Task<Stream> OpenDownloadStreamAsync(Mod mod, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mod);

        if (string.IsNullOrEmpty(mod.DownloadUrl))
            throw new ModNotFoundException(mod.Id, $"Mod '{mod.Id}' has no download URL.");

        Exception? lastFailure = null;
        var attempt = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            HttpResponseMessage? response = null;
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(_config.DownloadTimeoutSeconds));
                using var request = new HttpRequestMessage(HttpMethod.Get, mod.DownloadUrl);
                ApplyUserAgent(request);
                response = await _http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                    .ConfigureAwait(false);

                var status = (int)response.StatusCode;
                if (status is >= 200 and < 300)
                {
                    var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    // The caller owns the returned stream, but it also owns the response's
                    // connection. Wrap them together so disposing the stream releases both;
                    // returning the bare content stream leaked the HttpResponseMessage.
                    var owned = new ResponseOwningStream(stream, response);
                    response = null;
                    return owned;
                }

                // Permanent client error (except rate limiting) — fail fast
                if (status is >= 400 and < 500 and not 429)
                    throw new ModDownloadException(
                        $"Download failed for '{mod.FileName}'", status, mod.DownloadUrl);

                // Transient (429, 5xx) — retry
                lastFailure = new ModDownloadException(
                    $"Download failed for '{mod.FileName}'", status, mod.DownloadUrl);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Timeout — retry
                lastFailure = new ModDownloadException(
                    $"Download timed out for '{mod.FileName}'", url: mod.DownloadUrl);
            }
            catch (HttpRequestException ex)
            {
                // DNS failure, connection reset — retry
                lastFailure = new ModDownloadException(
                    $"Download failed for '{mod.FileName}': {ex.Message}", url: mod.DownloadUrl, inner: ex);
            }
            finally
            {
                response?.Dispose();
            }

            attempt++;
            if (attempt >= _config.MaxRetries)
                throw lastFailure ?? new ModDownloadException(
                    $"Download failed for '{mod.FileName}'", url: mod.DownloadUrl);

            await Task.Delay(BackoffDelay(attempt), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Pick the most recent version matching a Minecraft version and loader.
    /// Matching is case-insensitive. When a loader is explicitly requested and no candidate
    /// declares it, returns null rather than selecting an incompatible artifact.</summary>
    public static ModVersionCandidate? SelectLatest(
        IReadOnlyList<ModVersionCandidate> candidates, string? mcVersion, string? loader)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0)
            return null;

        var byNet = !string.IsNullOrWhiteSpace(mcVersion)
            ? candidates
                .Where(c => c.GameVersions.Contains(mcVersion, StringComparer.OrdinalIgnoreCase))
                .ToList()
            : candidates.ToList();

        if (byNet.Count == 0)
            return null;

        if (!string.IsNullOrEmpty(loader))
        {
            byNet = byNet
                .Where(c => c.Loaders.Contains(loader, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (byNet.Count == 0)
                return null;
        }

        return byNet.OrderByDescending(c => c.PublishedAt).First();
    }

    // ── Retry ──────────────────────────────────────────────────

    private HttpRequestMessage ConfigureApiRequest(HttpRequestMessage request)
    {
        _configureApiRequest?.Invoke(request);
        return request;
    }

    private void ApplyUserAgent(HttpRequestMessage request)
    {
        if (_requestUserAgent != null && request.Headers.UserAgent.Count == 0)
            request.Headers.UserAgent.ParseAdd(_requestUserAgent);
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(
        Func<HttpRequestMessage> requestFactory, int timeoutSeconds, CancellationToken ct)
    {
        var attempt = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            using var request = requestFactory();
            ApplyUserAgent(request);
            HttpResponseMessage? response = null;

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                response = await _http.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                    return response;

                // Non-transient client error (4xx except 429) — fail fast
                if ((int)response.StatusCode is >= 400 and < 500 and not 429)
                {
                    var statusCode = (int)response.StatusCode;
                    var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    response.Dispose();
                    throw new ModProviderException(_source, $"HTTP {statusCode}: {body}", statusCode);
                }

                // Transient (429, 5xx) — fall through to retry
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Timeout — retry
            }
            catch (HttpRequestException ex)
            {
                // DNS failure, connection reset — retry
                if (attempt >= _config.MaxRetries)
                    throw new ModProviderException(_source,
                        $"Request failed after {_config.MaxRetries} retries: {ex.Message}", inner: ex);
            }

            // Reaching here means the last response was transient (429/5xx) or a timeout;
            // release it so retries don't hold pooled connections. Success/4xx paths already
            // dispose, and the fix here closes the leak on every retried attempt.
            response?.Dispose();

            attempt++;
            if (attempt >= _config.MaxRetries)
            {
                var status = response?.StatusCode.ToString() ?? "timeout";
                throw new ModProviderException(_source,
                    $"Request failed after {_config.MaxRetries} retries. Last status: {status}");
            }

            await Task.Delay(BackoffDelay(attempt), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Pairs an HTTP content stream with its response so a caller disposing the returned
    /// download stream also releases the connection.</summary>
    private sealed class ResponseOwningStream : Stream
    {
        private readonly Stream _inner;
        private readonly HttpResponseMessage _response;

        public ResponseOwningStream(Stream inner, HttpResponseMessage response)
        {
            _inner = inner;
            _response = response;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            => _inner.ReadAsync(buffer, ct);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => _inner.Write(buffer);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
            => _inner.WriteAsync(buffer, ct);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync().ConfigureAwait(false);
            _response.Dispose();
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    [SuppressMessage("Security", "CA5394:Do not use insecure randomness",
        Justification = "Retry jitter, not a security decision: the value only spreads concurrent " +
                        "retries in time and never reaches a token, key, nonce or file name.")]
    private int BackoffDelay(int attempt)
        => Math.Min(_config.RetryBaseDelayMs * (1 << (attempt - 1)), 30_000)
           + Random.Shared.Next(0, 1000);

    /// <summary>Thread-safe in-memory cache for search results with TTL.</summary>
    private sealed class SearchCache
    {
        private readonly ConcurrentDictionary<string, CacheEntry> _cache = new();
        private readonly int _ttlSeconds;

        public SearchCache(int ttlSeconds) => _ttlSeconds = ttlSeconds;

        public bool TryGet(string key, out IReadOnlyList<ModSearchResult> results)
        {
            if (_cache.TryGetValue(key, out var entry) && !entry.IsExpired)
            {
                results = entry.Results;
                return true;
            }

            _cache.TryRemove(key, out _);
            results = [];
            return false;
        }

        public void Set(string key, IReadOnlyList<ModSearchResult> results)
            => _cache[key] = new CacheEntry(results, _ttlSeconds);

        private sealed record CacheEntry(IReadOnlyList<ModSearchResult> Results, int TtlSeconds)
        {
            private readonly long _expiresAt = Environment.TickCount64 + TtlSeconds * 1000L;
            public bool IsExpired => Environment.TickCount64 >= _expiresAt;
        }
    }
}
