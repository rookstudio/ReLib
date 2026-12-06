using System.IO.Compression;
using System.Net;
using System.Text;
using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Import.Importers;

namespace ReLib.Mods.Import.Tests;

public sealed class CurseForgeImporterTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(), "relib-curse-import-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task TryImportAsync_MissingManifest_ReturnsNull()
    {
        var pack = CreateZip(("README.txt", "not a pack"));
        var importer = new CurseForgeImporter(new HttpClient(new StubHandler()));

        var result = await importer.TryImportAsync(pack, InstanceDir());

        result.Should().BeNull();
    }

    [Fact]
    public async Task TryImportAsync_MalformedManifest_ThrowsTypedImportFailure()
    {
        var pack = CreateZip(("manifest.json", "{"));
        var importer = new CurseForgeImporter(new HttpClient(new StubHandler()));

        var act = () => importer.TryImportAsync(pack, InstanceDir());

        await act.Should().ThrowAsync<ModpackImportException>();
    }

    [Fact]
    public async Task TryImportAsync_WithoutApiKey_RequiresManualResolutionAndMakesNoRequest()
    {
        var handler = new StubHandler();
        var importer = new CurseForgeImporter(new HttpClient(handler));

        var act = () => importer.TryImportAsync(CreatePack(), InstanceDir());

        var error = await act.Should().ThrowAsync<CurseForgeImportBlockedException>();
        error.Which.Reason.Should().Be(CurseForgeImportBlockReason.ApiKeyRequired);
        error.Which.ErrorCode.Should().Be(CurseForgeImportBlockedException.Code);
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task TryImportAsync_OfficialUrl_DownloadsAndParsesLoaderAndOverrides()
    {
        const string apiUrl = "https://api.curseforge.com/v1/mods/42/files/12345678";
        const string downloadUrl = "https://cdn.example/allowed.jar";
        var handler = new StubHandler();
        handler.AddJson(apiUrl,
            """
            {"data":{"id":12345678,"modId":42,"displayName":"allowed.jar",
              "fileName":"allowed.jar","fileLength":4,
              "downloadUrl":"https://cdn.example/allowed.jar",
              "fileDate":"2024-01-01T00:00:00Z",
              "hashes":[{"value":"fb467bb25be45fcf0c84c03ce5801abd5a28c1fd","algo":1}]}}
            """);
        handler.AddBytes(downloadUrl, [0x50, 0x4B, 0x03, 0x04]);
        var importer = new CurseForgeImporter(new HttpClient(handler), "test-key");
        var instance = InstanceDir();

        var result = await importer.TryImportAsync(CreatePack(), instance);

        result.Should().NotBeNull();
        result!.McVersion.Should().Be("1.20.1");
        result.Loader.Should().Be("forge");
        result.LoaderVersion.Should().Be("47.2.0");
        result.Mods.Should().ContainSingle(m => m.FileName == "allowed.jar");
        File.Exists(Path.Combine(instance, "mods", "allowed.jar")).Should().BeTrue();
        File.ReadAllText(Path.Combine(instance, "config", "settings.toml")).Should().Be("setting=true");
        handler.Requests.Should().ContainInOrder(apiUrl, downloadUrl);
    }

    [Fact]
    public async Task TryImportAsync_MissingOfficialUrl_ThrowsBlockedAndDoesNotGuessCdnUrl()
    {
        const string apiUrl = "https://api.curseforge.com/v1/mods/42/files/12345678";
        var handler = new StubHandler();
        handler.AddJson(apiUrl,
            """
            {"data":{"id":12345678,"modId":42,"displayName":"blocked.jar",
              "fileName":"blocked.jar","fileLength":0,"downloadUrl":null,
              "hashes":[]}}
            """);
        var importer = new CurseForgeImporter(new HttpClient(handler), "test-key");

        var act = () => importer.TryImportAsync(CreatePack(), InstanceDir());

        var error = await act.Should().ThrowAsync<CurseForgeImportBlockedException>();
        error.Which.Reason.Should().Be(CurseForgeImportBlockReason.NoDownloadUrl);
        handler.Requests.Should().Contain(apiUrl);
        handler.Requests.Should().NotContain(url => url.Contains("forgecdn.net", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TryImportAsync_HttpFailure_ThrowsAndCleansPartialDownloads()
    {
        var pack = CreatePack(includeSecondFile: true);
        var handler = new StubHandler();
        handler.AddJson("https://api.curseforge.com/v1/mods/42/files/12345678",
            """
            {"data":{"id":12345678,"modId":42,"displayName":"first.jar",
              "fileName":"first.jar","fileLength":3,
              "downloadUrl":"https://cdn.example/first.jar",
              "fileDate":"2024-01-01T00:00:00Z",
              "hashes":[{"value":"7037807198c22a7d2b0807371d763779a84fdfcf","algo":1}]}}
            """);
        handler.AddBytes("https://cdn.example/first.jar", [1, 2, 3]);
        handler.AddStatus("https://api.curseforge.com/v1/mods/43/files/87654321", HttpStatusCode.BadGateway);
        var importer = new CurseForgeImporter(new HttpClient(handler), "test-key");
        var instance = InstanceDir();

        var act = () => importer.TryImportAsync(pack, instance);

        await act.Should().ThrowAsync<ModpackImportException>();
        File.Exists(Path.Combine(instance, "mods", "first.jar")).Should().BeFalse();
    }

    [Fact]
    public async Task TryImportAsync_Cancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var importer = new CurseForgeImporter(new HttpClient(new StubHandler()), "test-key");

        var act = () => importer.TryImportAsync(CreatePack(), InstanceDir(), ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best effort cleanup.
        }

        GC.SuppressFinalize(this);
    }

    private string CreatePack(bool includeSecondFile = false)
    {
        var second = includeSecondFile
            ? ", {\"projectID\":43,\"fileID\":87654321,\"required\":true}"
            : "";
        var manifest = $$"""
            {
              "manifestType": "minecraftModpack",
              "manifestVersion": 1,
              "name": "Test Pack",
              "version": "1.0",
              "minecraft": {
                "version": "1.20.1",
                "modLoaders": [{ "id": "forge-47.2.0", "primary": true }]
              },
              "files": [
                { "projectID": 42, "fileID": 12345678, "required": true }{{second}}
              ]
            }
            """;
        return CreateZip(
            ("manifest.json", manifest),
            ("overrides/config/settings.toml", "setting=true"));
    }

    private string CreateZip(params (string Path, string Content)[] entries)
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, $"pack-{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return path;
    }

    private string InstanceDir() => Path.Combine(_tempDir, $"instance-{Guid.NewGuid():N}");

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Func<HttpResponseMessage>> _responses = [];
        public List<string> Requests { get; } = [];

        public void AddJson(string url, string json) =>
            _responses[url] = () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };

        public void AddBytes(string url, byte[] content) =>
            _responses[url] = () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(content),
            };

        public void AddStatus(string url, HttpStatusCode status) =>
            _responses[url] = () => new HttpResponseMessage(status);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? "";
            Requests.Add(url);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_responses.TryGetValue(url, out var response)
                ? response()
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
