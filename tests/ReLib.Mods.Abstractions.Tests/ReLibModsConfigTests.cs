using FluentAssertions;

namespace ReLib.Mods.Abstractions.Tests;

/// <summary>Composition rules for <see cref="ReLibModsConfig.UserAgent"/>.
/// Modrinth's API terms require a descriptive User-Agent carrying a contact route, and
/// CurseForge's Core API expects the caller to identify itself, so the composed value must
/// never be empty and must always keep the library's own token.</summary>
public class ReLibModsConfigTests
{
    [Fact]
    public void UserAgent_WhenCallerSetsNothing_ShouldBeLibraryTokenOnly()
    {
        var config = new ReLibModsConfig();

        config.UserAgent.Should().Be(ReLibModsConfig.LibraryUserAgent);
    }

    [Fact]
    public void LibraryUserAgent_ShouldCarryProductVersionAndContactRoute()
    {
        var token = ReLibModsConfig.LibraryUserAgent;

        token.Should().StartWith("ReLib.Mods/");
        token.Should().Contain("(+https://github.com/ReLauncherMC/ReLib.Mods)");
        // MinVer stamps "+<sha>" onto the informational version; a commit hash in a
        // request header is noise, and '+' before the contact route would read as part
        // of the version token.
        token.Should().NotContain("++");
        token[..token.IndexOf(' ', StringComparison.Ordinal)]
            .Should().NotContain("+");
    }

    [Fact]
    public void UserAgent_WhenCallerSetsProduct_ShouldPrependItBeforeLibraryToken()
    {
        var config = new ReLibModsConfig { UserAgent = "MyLauncher/2.0" };

        config.UserAgent.Should().Be($"MyLauncher/2.0 {ReLibModsConfig.LibraryUserAgent}");
    }

    [Fact]
    public void UserAgent_WhenCallerValueAlreadyCarriesLibraryToken_ShouldNotDoubleIt()
    {
        var alreadyComposed = $"MyLauncher/2.0 {ReLibModsConfig.LibraryUserAgent}";

        var config = new ReLibModsConfig { UserAgent = alreadyComposed };

        config.UserAgent.Should().Be(alreadyComposed);
        Occurrences(config.UserAgent, "ReLib.Mods/").Should().Be(1);
    }

    [Fact]
    public void UserAgent_ShouldRoundTripThroughTheProperty()
    {
        var config = new ReLibModsConfig { UserAgent = "MyLauncher/2.0" };

        var reassigned = new ReLibModsConfig { UserAgent = config.UserAgent };

        reassigned.UserAgent.Should().Be(config.UserAgent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\r\n")]
    public void UserAgent_WhenCallerValueIsBlank_ShouldBeTreatedAsUnset(string blank)
    {
        var config = new ReLibModsConfig { UserAgent = blank };

        config.UserAgent.Should().Be(ReLibModsConfig.LibraryUserAgent);
    }

    [Fact]
    public void UserAgent_ShouldTrimSurroundingWhitespaceFromTheCallerValue()
    {
        var config = new ReLibModsConfig { UserAgent = "  MyLauncher/2.0  " };

        config.UserAgent.Should().Be($"MyLauncher/2.0 {ReLibModsConfig.LibraryUserAgent}");
    }

    [Fact]
    public void UserAgent_WithExpressionCopy_ShouldPreserveTheCallerValue()
    {
        var config = new ReLibModsConfig { UserAgent = "MyLauncher/2.0" };

        var copy = config with { ApiTimeoutSeconds = 30 };

        copy.UserAgent.Should().Be($"MyLauncher/2.0 {ReLibModsConfig.LibraryUserAgent}");
        copy.ApiTimeoutSeconds.Should().Be(30);
    }

    [Fact]
    public void UserAgent_WithExpressionCopyOfADefaultConfig_ShouldStayAtTheLibraryToken()
    {
        var copy = new ReLibModsConfig() with { MaxRetries = 5 };

        copy.UserAgent.Should().Be(ReLibModsConfig.LibraryUserAgent);
    }

    [Fact]
    public void UserAgent_ShouldBeParseableAsAProductHeaderValue()
    {
        // A provider applies the value with HttpHeaders.ParseAdd; an unparseable
        // composition would throw at request time rather than at configuration time.
        var config = new ReLibModsConfig { UserAgent = "MyLauncher/2.0 (+https://example.invalid/l)" };

        using var client = new HttpClient();
        var act = () => client.DefaultRequestHeaders.UserAgent.ParseAdd(config.UserAgent);

        act.Should().NotThrow();
        client.DefaultRequestHeaders.UserAgent.ToString().Should().Contain("ReLib.Mods/");
    }

    private static int Occurrences(string haystack, string needle)
    {
        var count = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
