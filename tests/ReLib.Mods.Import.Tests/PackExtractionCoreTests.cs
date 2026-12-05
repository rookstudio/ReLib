using System.IO.Compression;
using System.Net;
using System.Text;
using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Tests;

public class PackExtractionCoreTests
{
    // ── Slugify ────────────────────────────────────────────────

    [Theory]
    [InlineData("My Mod", "my-mod")]
    [InlineData("Foo.Bar", "foo-bar")]
    [InlineData("UPPER_case-Name", "upper_case-name")]
    [InlineData("  My  Mod  ", "my-mod")]
    [InlineData("My...Mod", "my-mod")]
    [InlineData("a_b-c", "a_b-c")]
    public void Slugify_ProducesFilesystemSafeSlug(string name, string expected)
        => PackExtractionCore.Slugify(name).Should().Be(expected);

    [Fact]
    public void Slugify_AllPunctuation_ReturnsRandomFallback()
    {
        var slug = PackExtractionCore.Slugify("!!! ???");
        slug.Should().NotBeNullOrEmpty();
        slug.Should().MatchRegex("^[0-9a-f]{8}$");
    }

    // ── Zip extraction ─────────────────────────────────────────

    [Fact]
    public void ExtractOverrides_ExtractsOnlyOverridesPrefix()
    {
        var pack = CreateZip(
            ("overrides/config/foo.cfg", "foo"),
            ("overrides/mods/bar.jar", "bar"),
            ("manifest.json", "{}"),
            ("mods/not-an-override.jar", "nope"));

        var instance = NewTempDir();
        var core = new PackExtractionCore(new HttpClient());

        var files = core.ExtractOverrides(pack, instance);

        files.Should().HaveCount(2);
        File.ReadAllText(Path.Combine(instance, "config", "foo.cfg")).Should().Be("foo");
        File.ReadAllText(Path.Combine(instance, "mods", "bar.jar")).Should().Be("bar");
        Directory.Exists(Path.Combine(instance, "mods", "not-an-override.jar")).Should().BeFalse();
    }

    [Fact]
    public void ExtractOverrides_SkipsZipSlipEntries_WithWarning()
    {
        var pack = CreateZip(
            ("overrides/ok.txt", "ok"),
            ("overrides/../../evil.txt", "evil"));

        var instance = NewTempDir();
        var outside = Path.Combine(Path.GetTempPath(), $"evil-{Guid.NewGuid():N}.txt");
        try
        {
            var warnings = new List<string>();
            var files = new PackExtractionCore(new HttpClient())
                .ExtractOverrides(pack, instance, warnings);

            files.Should().ContainSingle();
            warnings.Should().ContainSingle(w => w.Contains("evil.txt"));
            File.Exists(outside).Should().BeFalse();
        }
        finally
        {
            if (File.Exists(outside)) File.Delete(outside);
        }
    }

    [Fact]
    public void ExtractOverrides_RejectsSymbolicLinkEntry()
    {
        var pack = CreateZip(("overrides/link", "target"));
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry("overrides/link")!;
            entry.ExternalAttributes = 0xA000 << 16;
        }

        var act = () => new PackExtractionCore(new HttpClient())
            .ExtractOverrides(pack, NewTempDir());

        act.Should().Throw<ModpackImportException>()
            .WithMessage("*symbolic link*");
    }

    [Fact]
    public void ExtractRootDirectories_ExtractsOnlyKnownDirs()
    {
        var pack = CreateZip(
            ("mods/a.jar", "a"),
            ("config/settings.toml", "s"),
            ("bin/modpack.jar", "b"),
            ("README.txt", "r"));

        var instance = NewTempDir();
        var core = new PackExtractionCore(new HttpClient());

        var files = core.ExtractRootDirectories(pack, instance, ["mods", "config"]);

        files.Should().HaveCount(2);
        File.ReadAllText(Path.Combine(instance, "mods", "a.jar")).Should().Be("a");
        File.ReadAllText(Path.Combine(instance, "config", "settings.toml")).Should().Be("s");
        File.Exists(Path.Combine(instance, "bin", "modpack.jar")).Should().BeFalse();
    }

    [Fact]
    public void ExtractRootContent_ExtractsWholeRoot_ExcludesJunk()
    {
        var pack = CreateZip(
            ("minecraft/options.txt", "alpha:1"),
            ("minecraft/servers.dat", "servers"),
            ("minecraft/saves/world/level.dat", "level"),
            ("minecraft/resourcepacks/pack.zip", "pack"),
            ("minecraft/mods/m.jar", "m"),
            ("minecraft/logs/latest.log", "junk"),
            ("minecraft/crash-reports/crash.txt", "junk"),
            ("minecraft/.mixin.out/out.txt", "junk"));

        var instance = NewTempDir();
        var core = new PackExtractionCore(new HttpClient());
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "logs", "crash-reports", "screenshots", ".mixin.out" };

        var files = core.ExtractRootContent(pack, instance, excluded, contentRoot: "minecraft/");

        files.Should().Contain(
            Path.Combine(instance, "options.txt"),
            Path.Combine(instance, "servers.dat"),
            Path.Combine(instance, "saves", "world", "level.dat"),
            Path.Combine(instance, "resourcepacks", "pack.zip"),
            Path.Combine(instance, "mods", "m.jar"));
        File.Exists(Path.Combine(instance, "logs", "latest.log")).Should().BeFalse();
        File.Exists(Path.Combine(instance, "crash-reports", "crash.txt")).Should().BeFalse();
        File.Exists(Path.Combine(instance, ".mixin.out", "out.txt")).Should().BeFalse();
    }

    [Fact]
    public void ExtractRootDirectories_WithContentRoot_ExtractsUnderPrefixOnly()
    {
        var pack = CreateZip(
            ("minecraft/mods/a.jar", "a"),
            ("minecraft/config/settings.toml", "s"),
            ("mods/root.jar", "root"),   // outside contentRoot: must be ignored
            ("README.txt", "r"));

        var instance = NewTempDir();
        var core = new PackExtractionCore(new HttpClient());

        var files = core.ExtractRootDirectories(pack, instance, ["mods", "config"],
            contentRoot: "minecraft/");

        files.Should().HaveCount(2);
        File.ReadAllText(Path.Combine(instance, "mods", "a.jar")).Should().Be("a");
        File.ReadAllText(Path.Combine(instance, "config", "settings.toml")).Should().Be("s");
        File.Exists(Path.Combine(instance, "mods", "root.jar")).Should().BeFalse();
        File.Exists(Path.Combine(instance, "README.txt")).Should().BeFalse();
    }

    [Fact]
    public void ExtractRootDirectories_SkipsZipSlipEntries_WithWarning()
    {
        var pack = CreateZip(
            ("mods/../../evil.txt", "evil"),
            ("mods/good.jar", "good"));

        var instance = NewTempDir();
        var outside = Path.Combine(Path.GetTempPath(), $"evil-{Guid.NewGuid():N}.txt");
        try
        {
            var warnings = new List<string>();
            var files = new PackExtractionCore(new HttpClient())
                .ExtractRootDirectories(pack, instance, ["mods"], warnings);

            files.Should().ContainSingle();
            warnings.Should().ContainSingle();
            File.Exists(outside).Should().BeFalse();
        }
        finally
        {
            if (File.Exists(outside)) File.Delete(outside);
        }
    }

    // ── Download ───────────────────────────────────────────────

    [Fact]
    public async Task DownloadFile_RetriesTransientFailures_ThenSucceeds()
    {
        var calls = 0;
        var handler = new CountingHandler(_ => calls++ == 2
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("jar-data", Encoding.UTF8) }
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var core = new PackExtractionCore(new HttpClient(handler));

        var target = Path.Combine(NewTempDir(), "mod.jar");
        await core.DownloadFileAsync("https://files.example/mod.jar", target);

        File.ReadAllText(target).Should().Be("jar-data");
        calls.Should().Be(3);
    }

    [Fact]
    public async Task DownloadFile_ThrowsImportException_OnPermanent404()
    {
        var calls = 0;
        var handler = new CountingHandler(_ => { calls++; return new HttpResponseMessage(HttpStatusCode.NotFound); });
        var core = new PackExtractionCore(new HttpClient(handler));

        var act = () => core.DownloadFileAsync("https://files.example/mod.jar", Path.Combine(NewTempDir(), "m.jar"));

        await act.Should().ThrowAsync<ModpackImportException>();
        calls.Should().Be(1); // Permanent errors are not retried
    }

    [Fact]
    public async Task DownloadWithMirrors_TriesEachUrl_UntilOneSucceeds()
    {
        var urls = new List<string> { "https://mirror-1.example/mod.jar", "https://mirror-2.example/mod.jar" };
        var handler = new CountingHandler(req =>
        {
            if (req.RequestUri!.Host == "mirror-1.example")
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok", Encoding.UTF8) };
        });
        var core = new PackExtractionCore(new HttpClient(handler));

        var target = Path.Combine(NewTempDir(), "mod.jar");
        await core.DownloadWithMirrorsAsync(urls, target);

        File.ReadAllText(target).Should().Be("ok");
    }

    [Fact]
    public async Task DownloadWithMirrors_AllFail_ThrowsImportException()
    {
        var handler = new CountingHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var core = new PackExtractionCore(new HttpClient(handler), maxRetries: 1);

        var act = () => core.DownloadWithMirrorsAsync(
            ["https://a.example/m.jar", "https://b.example/m.jar"], Path.Combine(NewTempDir(), "m.jar"));

        await act.Should().ThrowAsync<ModpackImportException>();
    }

    // ── Composite dispatch ─────────────────────────────────────

    [Fact]
    public async Task Composite_DispatchesOnDeclaredFormat_WithoutTrialAndError()
    {
        var mrpack = Path.Combine(NewTempDir(), "pack.mrpack");
        await File.WriteAllBytesAsync(mrpack, []);

        var mrPackImporter = new FakeImporter(ImportPackFormat.MrPack);
        var otherImporter = new FakeImporter(null);
        var composite = new Importers.CompositeModpackImporter([otherImporter, mrPackImporter]);

        var result = await composite.TryImportAsync(mrpack, NewTempDir());

        result.Should().NotBeNull();
        mrPackImporter.Called.Should().BeTrue();
        otherImporter.Called.Should().BeFalse();
    }

    // ── Helpers ────────────────────────────────────────────────

    private sealed class FakeImporter : Importers.IModpackImporter
    {
        public ImportPackFormat? Format { get; }
        public bool Called { get; private set; }

        public FakeImporter(ImportPackFormat? format) => Format = format;

        public Task<ImportResult?> TryImportAsync(
            string packPath, string instanceDir,
            IProgress<double>? progress = null, CancellationToken ct = default)
        {
            Called = true;
            return Task.FromResult<ImportResult?>(new ImportResult
            {
                InstanceId = "fake",
                Name = "Fake",
            });
        }
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        private readonly Action<HttpRequestMessage>? _before;

        public CountingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond, Action<HttpRequestMessage>? before = null)
        {
            _respond = respond;
            _before = before;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            _before?.Invoke(request);
            return Task.FromResult(_respond(request));
        }
    }

    private static string CreateZip(params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pack-{Guid.NewGuid():N}.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
        }
        return path;
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"relib-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
