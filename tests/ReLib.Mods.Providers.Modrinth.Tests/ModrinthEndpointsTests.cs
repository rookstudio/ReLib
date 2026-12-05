using FluentAssertions;
using ReLib.Mods.Providers.Modrinth.Json;

namespace ReLib.Mods.Providers.Modrinth.Tests;

public class ModrinthEndpointsTests
{
    [Fact]
    public void Search_ShouldBuildCorrectUrl()
    {
        var url = ModrinthEndpoints.Search("jei", 10);
        url.Should().Be("https://api.modrinth.com/v2/search?query=jei&limit=10&offset=0");
    }

    [Fact]
    public void Search_ShouldEncodeQuery()
    {
        var url = ModrinthEndpoints.Search("project z");
        url.Should().Contain("project%20z");
    }

    [Fact]
    public void Project_ShouldBuildCorrectUrl()
    {
        var url = ModrinthEndpoints.Project("ABC123");
        url.Should().Be("https://api.modrinth.com/v2/project/ABC123");
    }

    [Fact]
    public void ProjectVersions_ShouldBuildCorrectUrl()
    {
        var url = ModrinthEndpoints.ProjectVersions("ABC123");
        url.Should().Be("https://api.modrinth.com/v2/project/ABC123/version");
    }

    [Fact]
    public void Version_ShouldBuildCorrectUrl()
    {
        var url = ModrinthEndpoints.Version("ver123");
        url.Should().Be("https://api.modrinth.com/v2/version/ver123");
    }

    [Fact]
    public void VersionFile_ShouldBuildCorrectUrl()
    {
        var url = ModrinthEndpoints.VersionFile("abc123", "sha1");
        url.Should().Be("https://api.modrinth.com/v2/version_file/abc123?algorithm=sha1");
    }
}

public class ModrinthJsonTests
{
    [Fact]
    public void ModrinthSearchHit_ShouldDeserializeFromJson()
    {
        var json = """{"project_id":"ABC","title":"JEI","description":"Recipe viewer","author":"mezz","icon_url":"https://icon.png","downloads":1000}""";
        var hit = System.Text.Json.JsonSerializer.Deserialize<ModrinthSearchHit>(json);

        hit.Should().NotBeNull();
        hit!.ProjectId.Should().Be("ABC");
        hit.Title.Should().Be("JEI");
        hit.Description.Should().Be("Recipe viewer");
        hit.Author.Should().Be("mezz");
        hit.IconUrl.Should().Be("https://icon.png");
        hit.Downloads.Should().Be(1000);
    }

    [Fact]
    public void ModrinthVersionResponse_ShouldDeserializeWithFiles()
    {
        var json = """{"id":"ver1","project_id":"ABC","name":"JEI 1.21","version_number":"1.0","files":[{"hashes":{"sha1":"abc123"},"url":"https://dl.jar","filename":"jei-1.21.jar","primary":true,"size":1000}]}""";
        var version = System.Text.Json.JsonSerializer.Deserialize<ModrinthVersionResponse>(json);

        version.Should().NotBeNull();
        version!.Id.Should().Be("ver1");
        version.ProjectId.Should().Be("ABC");
        version.Name.Should().Be("JEI 1.21");
        version.Files.Should().HaveCount(1);
        version.Files[0].Filename.Should().Be("jei-1.21.jar");
        version.Files[0].Primary.Should().BeTrue();
        version.Files[0].Hashes.Sha1.Should().Be("abc123");
    }

    [Fact]
    public void ModrinthSearchResponse_ShouldDeserializeFullResponse()
    {
        var json = """{"hits":[{"project_id":"ABC","title":"JEI","description":"Recipe viewer","author":"mezz"}],"total_hits":1,"offset":0,"limit":20}""";
        var response = System.Text.Json.JsonSerializer.Deserialize<ModrinthSearchResponse>(json);

        response.Should().NotBeNull();
        response!.Hits.Should().HaveCount(1);
        response.TotalHits.Should().Be(1);
        response.Hits[0].Title.Should().Be("JEI");
    }
}
