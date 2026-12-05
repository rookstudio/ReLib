using System.Security.Cryptography;
using FluentAssertions;

namespace ReLib.Content.Tests;

public sealed class ContentInstallerTests
{
    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    [Fact]
    public async Task InstallAsync_AppliesArtifactsAndFiles()
    {
        var modBytes = "mod jar"u8.ToArray();
        var cfgBytes = "config content"u8.ToArray();
        var handler = new MockHttpHandler();
        handler.Return("http://cdn.test/mods/foo.jar", modBytes);
        handler.Return("http://cdn.test/config/foo.toml", cfgBytes);

        var gameDir = TempDir();
        var cacheDir = TempDir();
        try
        {
            var installer = new ContentInstaller(new ContentCache(cacheDir, new HttpClient(handler)), new HttpClient(handler));
            var pack = new ContentPack(
                BaseVersion: "1.21.1",
                Artifacts: [new Artifact("mods/foo.jar", Sha256(modBytes), modBytes.Length, new Uri("http://cdn.test/mods/foo.jar"))],
                Files: [new ContentFile("config/foo.toml", Sha256(cfgBytes), cfgBytes.Length, new Uri("http://cdn.test/config/foo.toml"))]);

            await installer.InstallAsync(pack, gameDir);

            File.ReadAllBytes(Path.Combine(gameDir, "mods", "foo.jar")).Should().BeEquivalentTo(modBytes);
            File.ReadAllBytes(Path.Combine(gameDir, "config", "foo.toml")).Should().BeEquivalentTo(cfgBytes);
        }
        finally { Directory.Delete(gameDir, recursive: true); Directory.Delete(cacheDir, recursive: true); }
    }

    [Fact]
    public async Task InstallAsync_HashMismatch_Throws()
    {
        var handler = new MockHttpHandler();
        handler.Return("http://cdn.test/bad.toml", "wrong!"u8.ToArray());

        var gameDir = TempDir();
        var cacheDir = TempDir();
        try
        {
            var installer = new ContentInstaller(new ContentCache(cacheDir, new HttpClient(handler)), new HttpClient(handler));
            var pack = new ContentPack(
                BaseVersion: "1.21.1",
                Artifacts: [],
                Files: [new ContentFile("bad.toml", new string('b', 64), 6, new Uri("http://cdn.test/bad.toml"))]);

            var act = () => installer.InstallAsync(pack, gameDir);
            await act.Should().ThrowAsync<InvalidDataException>();
            File.Exists(Path.Combine(gameDir, "bad.toml")).Should().BeFalse();
        }
        finally { Directory.Delete(gameDir, recursive: true); Directory.Delete(cacheDir, recursive: true); }
    }

    [Fact]
    public async Task InstallAsync_TraversalPath_Throws()
    {
        var gameDir = TempDir();
        var cacheDir = TempDir();
        try
        {
            var installer = new ContentInstaller(new ContentCache(cacheDir, new HttpClient(new MockHttpHandler())), new HttpClient());
            var pack = new ContentPack("1.21.1", Artifacts: [], Files:
            [
                new ContentFile("../escape.toml", new string('c', 64), 1, new Uri("http://cdn.test/escape.toml")),
            ]);

            var act = () => installer.InstallAsync(pack, gameDir);
            await act.Should().ThrowAsync<ArgumentException>();
        }
        finally { Directory.Delete(gameDir, recursive: true); Directory.Delete(cacheDir, recursive: true); }
    }

    [Fact]
    public async Task InstallAsync_GameDirectoryWithTrailingSeparator_StillInstalls()
    {
        var bytes = "pack file"u8.ToArray();
        var handler = new MockHttpHandler();
        handler.Return("http://cdn.test/config/trailing.toml", bytes);
        var gameDir = TempDir() + Path.DirectorySeparatorChar;
        var cacheDir = TempDir();

        try
        {
            var installer = new ContentInstaller(
                new ContentCache(cacheDir, new HttpClient(handler)), new HttpClient(handler));
            var pack = new ContentPack("1.21.1", Artifacts: [], Files:
            [
                new ContentFile("config/trailing.toml", Sha256(bytes), bytes.Length,
                    new Uri("http://cdn.test/config/trailing.toml")),
            ]);

            await installer.InstallAsync(pack, gameDir);

            File.Exists(Path.Combine(gameDir, "config", "trailing.toml")).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(Path.TrimEndingDirectorySeparator(gameDir), recursive: true);
            Directory.Delete(cacheDir, recursive: true);
        }
    }

    [Fact]
    public async Task InstallAsync_SkipIfExists_PreservesUserEdits()
    {
        var cfgBytes = "pack version"u8.ToArray();
        var handler = new MockHttpHandler();
        handler.Return("http://cdn.test/config/x.toml", cfgBytes);

        var gameDir = TempDir();
        var cacheDir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(gameDir, "config"));
            var target = Path.Combine(gameDir, "config", "x.toml");
            await File.WriteAllTextAsync(target, "user edited");

            var installer = new ContentInstaller(new ContentCache(cacheDir, new HttpClient(handler)), new HttpClient(handler));
            var pack = new ContentPack("1.21.1", Artifacts: [], Files:
            [
                new ContentFile("config/x.toml", Sha256(cfgBytes), cfgBytes.Length, new Uri("http://cdn.test/config/x.toml"), ContentConflictMode.SkipIfExists),
            ]);

            await installer.InstallAsync(pack, gameDir);
            File.ReadAllText(target).Should().Be("user edited");
        }
        finally { Directory.Delete(gameDir, recursive: true); Directory.Delete(cacheDir, recursive: true); }
    }

    [Fact]
    public async Task InstallAsync_Overwrite_ReplacesExisting()
    {
        var cfgBytes = "pack version"u8.ToArray();
        var handler = new MockHttpHandler();
        handler.Return("http://cdn.test/config/x.toml", cfgBytes);

        var gameDir = TempDir();
        var cacheDir = TempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(gameDir, "config"));
            await File.WriteAllTextAsync(Path.Combine(gameDir, "config", "x.toml"), "old");

            var installer = new ContentInstaller(new ContentCache(cacheDir, new HttpClient(handler)), new HttpClient(handler));
            var pack = new ContentPack("1.21.1", Artifacts: [], Files:
            [
                new ContentFile("config/x.toml", Sha256(cfgBytes), cfgBytes.Length, new Uri("http://cdn.test/config/x.toml"), ContentConflictMode.Overwrite),
            ]);

            await installer.InstallAsync(pack, gameDir);
            File.ReadAllBytes(Path.Combine(gameDir, "config", "x.toml")).Should().BeEquivalentTo(cfgBytes);
        }
        finally { Directory.Delete(gameDir, recursive: true); Directory.Delete(cacheDir, recursive: true); }
    }

    [Fact]
    public async Task InstallAsync_SharedArtifact_ReusesCache()
    {
        var modBytes = "shared mod"u8.ToArray();
        var sha = Sha256(modBytes);
        var handler = new MockHttpHandler();
        var url = "http://cdn.test/mods/shared.jar";
        handler.Return(url, modBytes);

        var gameDir1 = TempDir();
        var gameDir2 = TempDir();
        var cacheDir = TempDir();
        try
        {
            var installer = new ContentInstaller(new ContentCache(cacheDir, new HttpClient(handler)), new HttpClient(handler));
            var pack = new ContentPack("1.21.1", [new Artifact("mods/shared.jar", sha, modBytes.Length, new Uri(url))], []);

            await installer.InstallAsync(pack, gameDir1);
            await installer.InstallAsync(pack, gameDir2);

            File.Exists(Path.Combine(gameDir1, "mods", "shared.jar")).Should().BeTrue();
            File.Exists(Path.Combine(gameDir2, "mods", "shared.jar")).Should().BeTrue();
            Directory.EnumerateFiles(cacheDir, "*", SearchOption.AllDirectories).Count().Should().Be(1);
        }
        finally
        {
            Directory.Delete(gameDir1, recursive: true);
            Directory.Delete(gameDir2, recursive: true);
            Directory.Delete(cacheDir, recursive: true);
        }
    }

    [Fact]
    public async Task InstallAsync_FileWithoutSource_Throws()
    {
        var gameDir = TempDir();
        var cacheDir = TempDir();
        try
        {
            var installer = new ContentInstaller(new ContentCache(cacheDir, new HttpClient(new MockHttpHandler())), new HttpClient());
            var pack = new ContentPack("1.21.1", Artifacts: [], Files:
            [
                new ContentFile("config/x.toml", new string('d', 64), 1, null),
            ]);

            var act = () => installer.InstallAsync(pack, gameDir);
            await act.Should().ThrowAsync<InvalidOperationException>();
        }
        finally { Directory.Delete(gameDir, recursive: true); Directory.Delete(cacheDir, recursive: true); }
    }

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "relib-content-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
