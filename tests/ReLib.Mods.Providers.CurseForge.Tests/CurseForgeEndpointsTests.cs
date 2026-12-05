using FluentAssertions;
using ReLib.Mods.Providers.CurseForge.Json;

namespace ReLib.Mods.Providers.CurseForge.Tests;

public class CurseForgeEndpointsTests
{
    [Fact]
    public void Search_ShouldBuildCorrectUrl()
    {
        var url = CurseForgeEndpoints.Search("jei", 10);
        url.Should().Be("https://api.curseforge.com/v1/mods/search?gameId=432&searchFilter=jei&pageSize=10&index=0");
    }

    [Fact]
    public void Search_ShouldEncodeQuery()
    {
        var url = CurseForgeEndpoints.Search("project z");
        url.Should().Contain("project%20z");
    }

    [Fact]
    public void ModFiles_ShouldBuildCorrectUrl()
    {
        var url = CurseForgeEndpoints.ModFiles(12345, 10);
        url.Should().Be("https://api.curseforge.com/v1/mods/12345/files?pageSize=10&index=0");
    }

    [Fact]
    public void File_ShouldBuildCorrectUrl()
    {
        var url = CurseForgeEndpoints.File(12345, 67890);
        url.Should().Be("https://api.curseforge.com/v1/mods/12345/files/67890");
    }

    [Fact]
    public void Search_WithLoader_ShouldIncludeLoaderType()
    {
        var url = CurseForgeEndpoints.Search("jei", 10, loader: "fabric");
        url.Should().Contain("&modLoaderType=4");
    }
}

public class CurseForgeJsonTests
{
    [Fact]
    public void CurseForgeModData_ShouldDeserialize()
    {
        var json = """{"id":123,"name":"JEI","slug":"jei","summary":"Recipe viewer","authors":[{"id":1,"name":"mezz"}],"downloadCount":1000000,"isAvailable":true}""";
        var mod = System.Text.Json.JsonSerializer.Deserialize<CurseForgeModData>(json);

        mod.Should().NotBeNull();
        mod!.Id.Should().Be(123);
        mod.Name.Should().Be("JEI");
        mod.Slug.Should().Be("jei");
        mod.Summary.Should().Be("Recipe viewer");
        mod.Authors.Should().HaveCount(1);
        mod.Authors![0].Name.Should().Be("mezz");
        mod.DownloadCount.Should().Be(1000000);
        mod.IsAvailable.Should().BeTrue();
    }

    [Fact]
    public void CurseForgeSearchResponse_ShouldDeserialize()
    {
        var json = """{"data":[{"id":1,"name":"JEI","slug":"jei","summary":"Test","isAvailable":true}],"pagination":{"index":0,"pageSize":20,"resultCount":1,"totalCount":100}}""";
        var response = System.Text.Json.JsonSerializer.Deserialize<CurseForgeSearchResponse>(json);

        response.Should().NotBeNull();
        response!.Data.Should().HaveCount(1);
        response.Pagination.Should().NotBeNull();
        response.Pagination!.TotalCount.Should().Be(100);
    }

    [Fact]
    public void CurseForgeFileData_ShouldDeserialize()
    {
        var json = """{"id":999,"modId":123,"displayName":"JEI-1.21.jar","fileName":"JEI-1.21.jar","fileDate":"2024-01-15T00:00:00","fileLength":5000,"downloadUrl":"https://example.com/file.jar","gameVersions":["1.21"],"hashes":[{"value":"abc123","algo":1}],"releaseType":1}""";
        var file = System.Text.Json.JsonSerializer.Deserialize<CurseForgeFileData>(json);

        file.Should().NotBeNull();
        file!.Id.Should().Be(999);
        file.ModId.Should().Be(123);
        file.DisplayName.Should().Be("JEI-1.21.jar");
        file.FileName.Should().Be("JEI-1.21.jar");
        file.DownloadUrl.Should().Be("https://example.com/file.jar");
        file.GameVersions.Should().Contain("1.21");
        file.Hashes.Should().HaveCount(1);
        file.Hashes![0].Algo.Should().Be(1);
        file.Hashes[0].Value.Should().Be("abc123");
    }
}
