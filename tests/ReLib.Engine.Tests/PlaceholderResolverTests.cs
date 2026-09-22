using FluentAssertions;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Placeholders;

namespace ReLib.Engine.Tests;

public class PlaceholderResolverTests
{
    private static PlaceholderContext CreateContext() => new()
    {
        Player = new PlayerPlaceholders
        {
            Name = "Player1",
            Uuid = "abc-def-123",
            AccessToken = "token123",
            UserType = "msa",
            UserProperties = "{}",
        },
        Version = new VersionPlaceholders
        {
            Name = "1.20.4",
            Type = "release",
        },
        GamePaths = new GamePathsPlaceholders
        {
            GameDirectory = "/games/minecraft",
            AssetsRoot = "/games/minecraft/assets",
            AssetsIndexName = "12",
            NativesDirectory = "/games/minecraft/natives",
            Classpath = "/games/minecraft/libraries/*",
            ClasspathSeparator = ":",
        },
        Launcher = new LauncherPlaceholders
        {
            Name = "ReLib",
            Version = "1.0.0",
        },
    };

    private readonly PlaceholderResolver _resolver = new(new Dictionary<string, string>
    {
        ["profile_id"] = "profile1",
        ["auth_player_uuid"] = "abc-def-123",
        ["auth_xuid"] = "abc-def-123",
    });

    [Fact]
    public void Resolve_KnownPlaceholder_Substituted()
    {
        var result = _resolver.Resolve("--username ${auth_player_name}", CreateContext());

        result.Should().Be("--username Player1");
    }

    [Fact]
    public void Resolve_UnknownPlaceholder_LeftAsIs()
    {
        var result = _resolver.Resolve("--custom ${unknown_placeholder}", CreateContext());

        result.Should().Be("--custom ${unknown_placeholder}");
    }

    [Fact]
    public void Resolve_ClientId_AbsentResolvesToEmptyNotLiteral()
    {
        // Every 1.13+ manifest declares --clientId ${clientid}; an offline account supplies none.
        // The token must collapse to an empty string, never reach the JVM as literal "${clientid}".
        var result = _resolver.Resolve("--clientId ${clientid}", CreateContext());

        result.Should().Be("--clientId ");
    }

    [Fact]
    public void Resolve_ClientId_PresentSubstitutesFieldValue()
    {
        var ctx = CreateContext() with
        {
            Player = CreateContext().Player with { ClientId = "abc123" },
        };

        var result = _resolver.Resolve("--clientId ${clientid}", ctx);

        result.Should().Be("--clientId abc123");
    }

    [Fact]
    public void ResolveAll_ListWithMix_AllResolved()
    {
        var ctx = CreateContext();
        var args = new[] {
            "--username ${auth_player_name}",
            "--uuid ${auth_uuid}",
            "--accessToken ${auth_access_token}",
            "--unknown ${does_not_exist}",
        };

        var resolved = _resolver.ResolveAll(args, ctx);

        resolved.Should().HaveCount(4);
        resolved[0].Should().Be("--username Player1");
        resolved[1].Should().Be("--uuid abc-def-123");
        resolved[2].Should().Be("--accessToken token123");
        resolved[3].Should().Be("--unknown ${does_not_exist}");
    }

    [Fact]
    public void Resolve_AllKnownPlaceholders_NoExceptions()
    {
        var ctx = CreateContext();

        // Test every known placeholder resolves without error
        _resolver.Resolve("${auth_player_name}", ctx);
        _resolver.Resolve("${auth_uuid}", ctx);
        _resolver.Resolve("${auth_access_token}", ctx);
        _resolver.Resolve("${auth_session}", ctx);
        _resolver.Resolve("${user_type}", ctx);
        _resolver.Resolve("${user_properties}", ctx);
        _resolver.Resolve("${clientid}", ctx);
        _resolver.Resolve("${version_name}", ctx);
        _resolver.Resolve("${version_type}", ctx);
        _resolver.Resolve("${game_directory}", ctx);
        _resolver.Resolve("${assets_root}", ctx);
        _resolver.Resolve("${assets_index_name}", ctx);
        _resolver.Resolve("${launcher_name}", ctx);
        _resolver.Resolve("${launcher_version}", ctx);
        _resolver.Resolve("${natives_directory}", ctx);
        _resolver.Resolve("${classpath}", ctx);
        _resolver.Resolve("${classpath_separator}", ctx);
        _resolver.Resolve("${profile_id}", ctx);
        _resolver.Resolve("${library_directory}", ctx);
        _resolver.Resolve("${auth_player_uuid}", ctx);
        _resolver.Resolve("${auth_xuid}", ctx);

        // If we get here, no exception was thrown
        true.Should().BeTrue();
    }

    [Fact]
    public void ResolveLegacy_LegacyMinecraftArguments_Substituted()
    {
        var ctx = CreateContext();
        var legacy = "--username ${auth_player_name} --version ${version_name} " +
                     "--gameDir ${game_directory} --assetsDir ${assets_root}";

        var result = _resolver.ResolveLegacy(legacy, ctx);

        result.Should().Contain("--username Player1");
        result.Should().Contain("--version 1.20.4");
        result.Should().Contain("--gameDir /games/minecraft");
        result.Should().Contain("--assetsDir /games/minecraft/assets");
    }

    /// <summary>Every Minecraft up to 1.7.2 writes <c>--assetsDir ${game_assets}</c> in its
    /// minecraftArguments; <c>${assets_root}</c> only appears from 1.7.10 on. An unresolved
    /// <c>${game_assets}</c> reaches the JVM as a literal directory name and the whole legacy tier
    /// launches without sounds, music or language files.</summary>
    [Theory]
    // 1.2.5 through 1.5.2 (asset index "pre-1.6")
    [InlineData("${auth_player_name} ${auth_session} --gameDir ${game_directory} --assetsDir ${game_assets}")]
    // 1.6.4 (asset index "legacy")
    [InlineData("--username ${auth_player_name} --session ${auth_session} --version ${version_name} "
              + "--gameDir ${game_directory} --assetsDir ${game_assets}")]
    // 1.7.2 (asset index "legacy", token-based auth)
    [InlineData("--username ${auth_player_name} --version ${version_name} --gameDir ${game_directory} "
              + "--assetsDir ${game_assets} --uuid ${auth_uuid} --accessToken ${auth_access_token}")]
    public void ResolveLegacy_PreAssetsRootArguments_ResolveGameAssets(string minecraftArguments)
    {
        var result = _resolver.ResolveLegacy(minecraftArguments, CreateContext());

        result.Should().Contain("--assetsDir /games/minecraft/assets");
        result.Should().NotContain("${", "no placeholder may reach the JVM unresolved");
    }

    [Fact]
    public void Resolve_GameAssets_IsAnAliasOfAssetsRoot()
    {
        var ctx = CreateContext();

        _resolver.Resolve("${game_assets}", ctx)
            .Should().Be(_resolver.Resolve("${assets_root}", ctx));
    }

    [Fact]
    public void Resolve_NullPlaceholderContext_ThrowsArgumentNullException()
    {
        Action act = () => _resolver.Resolve("--test ${placeholder}", null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
