using System.Security.Cryptography;
using FluentAssertions;

namespace ReLib.Content.Tests;

public sealed class ContentCacheTests
{
    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    [Fact]
    public async Task GetAsync_DownloadsAndCaches()
    {
        var bytes = "mod bytes"u8.ToArray();
        var sha = Sha256(bytes);
        var handler = new MockHttpHandler();
        var url = new Uri("http://cdn.test/mods/foo.jar");
        handler.Return(url.ToString(), bytes);

        var root = TempDir();
        try
        {
            var cache = new ContentCache(root, new HttpClient(handler));
            var artifact = new Artifact("mods/foo.jar", sha, bytes.Length, url);

            var path = await cache.GetAsync(artifact);

            File.ReadAllBytes(path).Should().BeEquivalentTo(bytes);
            File.Exists(Path.Combine(root, sha[..2], sha)).Should().BeTrue();

            // A second call must not re-download: remove the source and it still works.
            handler.Return(url.ToString(), []); // would fail verification if fetched again
            _ = await cache.GetAsync(artifact);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task GetAsync_CorruptCachedEntry_IsRepairedFromSource()
    {
        var expected = "expected bytes"u8.ToArray();
        var sha = Sha256(expected);
        var handler = new MockHttpHandler();
        var url = new Uri("http://cdn.test/repair.bin");
        handler.Return(url.ToString(), expected);

        var root = TempDir();
        try
        {
            var cache = new ContentCache(root, new HttpClient(handler));
            var artifact = new Artifact("repair.bin", sha, expected.Length, url);
            var path = Path.Combine(root, sha[..2], sha);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "corrupt");

            var resolved = await cache.GetAsync(artifact);

            File.ReadAllBytes(resolved).Should().BeEquivalentTo(expected);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task GetAsync_CorruptDownload_ThrowsAndLeavesNoCacheEntry()
    {
        var expected = "expected bytes"u8.ToArray();
        var sha = Sha256(expected);
        var handler = new MockHttpHandler();
        var url = new Uri("http://cdn.test/bad.bin");
        handler.Return(url.ToString(), "corrupt!"u8.ToArray()); // wrong bytes

        var root = TempDir();
        try
        {
            var cache = new ContentCache(root, new HttpClient(handler));
            var artifact = new Artifact("bad.bin", sha, expected.Length, url);

            var act = () => cache.GetAsync(artifact);
            await act.Should().ThrowAsync<InvalidDataException>();

            Directory.Exists(root).Should().BeTrue();
            Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Should().BeEmpty();
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task GetAsync_MalformedHash_Throws()
    {
        var cache = new ContentCache(TempDir(), new HttpClient(new MockHttpHandler()));
        var artifact = new Artifact("x", "not-a-hash", 1, new Uri("http://cdn.test/x"));

        var act = () => cache.GetAsync(artifact);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task GetAsync_NoSourceAndNotCached_Throws()
    {
        var cache = new ContentCache(TempDir(), new HttpClient(new MockHttpHandler()));
        var artifact = new Artifact("x", new string('a', 64), 1, null);

        var act = () => cache.GetAsync(artifact);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ListAndRemove_ManageCacheEntries()
    {
        var bytes = "abc"u8.ToArray();
        var sha = Sha256(bytes);
        var handler = new MockHttpHandler();
        var url = new Uri("http://cdn.test/a.bin");
        handler.Return(url.ToString(), bytes);

        var root = TempDir();
        try
        {
            var cache = new ContentCache(root, new HttpClient(handler));
            await cache.GetAsync(new Artifact("a.bin", sha, bytes.Length, url));

            cache.ListShas().Should().Contain(sha);
            cache.Remove(sha).Should().BeTrue();
            cache.ListShas().Should().BeEmpty();
            cache.Remove(sha).Should().BeFalse(); // already gone
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "relib-content-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
