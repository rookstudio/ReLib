using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Tests;

public class ExceptionTests
{
    [Fact]
    public void ModNotFoundException_ShouldCarryModId()
    {
        var ex = new ModNotFoundException("test:123");

        ex.ErrorCode.Should().Be("MOD_NOT_FOUND");
        ex.ModId.Should().Be("test:123");
        ex.Message.Should().Contain("test:123");
    }

    [Fact]
    public void ModNotFoundException_ShouldUseCustomMessage()
    {
        var ex = new ModNotFoundException("x", "Custom error");

        ex.Message.Should().Be("Custom error");
    }

    [Fact]
    public void ModDownloadException_ShouldCarryHttpStatus()
    {
        var ex = new ModDownloadException("Download failed", httpStatus: 404, url: "https://dl/file.jar");

        ex.ErrorCode.Should().Be("DOWNLOAD_FAILED");
        ex.HttpStatusCode.Should().Be(404);
        ex.Url.Should().Be("https://dl/file.jar");
    }

    [Fact]
    public void ModDownloadException_ShouldSupportNullUrl()
    {
        var ex = new ModDownloadException("timeout");

        ex.HttpStatusCode.Should().BeNull();
        ex.Url.Should().BeNull();
    }

    [Fact]
    public void ModProviderException_ShouldCarrySource()
    {
        var ex = new ModProviderException(ModSource.Modrinth, "API unavailable");

        ex.ErrorCode.Should().Be("PROVIDER_ERROR");
        ex.ProviderSource.Should().Be(ModSource.Modrinth);
        ex.Message.Should().Contain("Modrinth");
    }

    [Fact]
    public void ModpackImportException_ShouldCarryPath()
    {
        var ex = new ModpackImportException("/path/to/pack.mrpack", "Invalid format");

        ex.ErrorCode.Should().Be("IMPORT_FAILED");
        ex.PackPath.Should().Be("/path/to/pack.mrpack");
        ex.Message.Should().Contain("pack.mrpack");
    }

    [Fact]
    public void ManifestCorruptedException_ShouldCarryPath()
    {
        var ex = new ManifestCorruptedException("/path/.mods.json", "Invalid JSON");

        ex.ErrorCode.Should().Be("MANIFEST_CORRUPTED");
        ex.ManifestPath.Should().Be("/path/.mods.json");
    }

    [Fact]
    public void AllExceptions_ShouldDeriveFromModsException()
    {
        var exceptions = new ModsException[]
        {
            new ModNotFoundException("a"),
            new ModDownloadException("b"),
            new ModProviderException(ModSource.Manual, "c"),
            new ModpackImportException("d", "e"),
            new ManifestCorruptedException("f", "g"),
        };

        foreach (var ex in exceptions)
            ex.Should().BeAssignableTo<ModsException>();
    }
}
