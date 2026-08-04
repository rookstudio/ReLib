using System.Text.Json;
using FluentAssertions;

namespace ReLib.Content.Tests;

public sealed class ContentPackJsonTests
{
    [Fact]
    public void RoundTrip_PreservesPack()
    {
        var pack = new ContentPack(
            BaseVersion: "1.21.1",
            Artifacts:
            [
                new Artifact("mods/foo.jar", new string('a', 64), 100, new Uri("http://cdn.test/mods/foo.jar")),
            ],
            Files:
            [
                new ContentFile("config/x.toml", new string('b', 64), 50, new Uri("http://cdn.test/config/x.toml"), ContentConflictMode.SkipIfExists),
            ]);

        var json = ContentPackJson.Serialize(pack);
        var roundTripped = ContentPackJson.Deserialize(json);

        roundTripped.BaseVersion.Should().Be("1.21.1");
        roundTripped.Artifacts.Should().ContainSingle(a =>
            a.Path == "mods/foo.jar" && a.Sha256 == new string('a', 64) && a.Size == 100);
        roundTripped.Files.Should().ContainSingle(f =>
            f.Path == "config/x.toml" && f.ConflictMode == ContentConflictMode.SkipIfExists);
    }

    [Fact]
    public void Deserialize_MissingBaseVersion_Throws()
    {
        var act = () => ContentPackJson.Deserialize("{ \"artifacts\": [] }");
        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void Deserialize_NullFields_Throws()
    {
        var json = """
            {
              "baseVersion": "1.21.1",
              "artifacts": [ { "size": 10 } ]
            }
            """;
        var act = () => ContentPackJson.Deserialize(json);
        act.Should().Throw<JsonException>();
    }
}
