using FluentAssertions;
using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Abstractions.Tests;

public class ModModelTests
{
    [Fact]
    public void Mod_WithRequiredProperties_ShouldCreateSuccessfully()
    {
        var mod = new Mod
        {
            Id = "modrinth:ABC123",
            Name = "JEI",
            FileName = "jei-1.21-fabric.jar",
            Source = ModSource.Modrinth,
        };

        mod.Id.Should().Be("modrinth:ABC123");
        mod.Name.Should().Be("JEI");
        mod.FileName.Should().Be("jei-1.21-fabric.jar");
        mod.Source.Should().Be(ModSource.Modrinth);
        mod.IsEnabled.Should().BeTrue();
    }

    [Fact]
    public void Mod_WithAllProperties_ShouldRoundtrip()
    {
        var mod = new Mod
        {
            Id = "curseforge:12345",
            Name = "OptiFine",
            FileName = "OptiFine_1.21.jar",
            Source = ModSource.CurseForge,
            Version = "1.21_HD_U_I5",
            ProjectId = "12345",
            FileId = "98765",
            DownloadUrl = "https://example.com/OptiFine_1.21.jar",
            Sha1 = "a" + new string('0', 39),
            Sha256 = "b" + new string('0', 63),
            IsEnabled = false,
        };

        mod.Id.Should().Be("curseforge:12345");
        mod.Version.Should().Be("1.21_HD_U_I5");
        mod.ProjectId.Should().Be("12345");
        mod.FileId.Should().Be("98765");
        mod.DownloadUrl.Should().Be("https://example.com/OptiFine_1.21.jar");
        mod.Sha1.Should().HaveLength(40);
        mod.Sha256.Should().HaveLength(64);
        mod.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public void ModSource_ShouldHaveFourValues()
    {
        var values = Enum.GetValues<ModSource>();
        values.Should().HaveCount(4);
        values.Should().Contain(ModSource.Manual);
        values.Should().Contain(ModSource.Modrinth);
        values.Should().Contain(ModSource.CurseForge);
        values.Should().Contain(ModSource.MrPack);
    }

    [Fact]
    public void ModSearchResult_WithRequiredProperties_ShouldCreateSuccessfully()
    {
        var result = new ModSearchResult
        {
            ProjectId = "ABC123",
            Name = "Just Enough Items",
            Description = "Easy item/recipe viewing",
            Author = "mezz",
            Source = ModSource.Modrinth,
        };

        result.ProjectId.Should().Be("ABC123");
        result.Name.Should().Be("Just Enough Items");
        result.Description.Should().Be("Easy item/recipe viewing");
        result.Author.Should().Be("mezz");
        result.Source.Should().Be(ModSource.Modrinth);
        result.Downloads.Should().Be(0);
    }

    [Fact]
    public void FileProgress_ShouldCalculatePercent()
    {
        var progress = new FileProgress
        {
            FileName = "test.jar",
            BytesDownloaded = 50,
            TotalBytes = 100,
        };

        progress.Percent.Should().Be(50.0);
    }

    [Fact]
    public void FileProgress_WithZeroTotal_ShouldReturnZeroPercent()
    {
        var progress = new FileProgress
        {
            FileName = "test.jar",
            BytesDownloaded = 50,
            TotalBytes = -1,
        };

        progress.Percent.Should().Be(0);
    }
}
