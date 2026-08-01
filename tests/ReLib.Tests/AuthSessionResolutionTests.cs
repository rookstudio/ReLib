using FluentAssertions;
using NSubstitute;
using ReLib.Auth.Abstractions;
using ReLib.TestKit.Fakes;

namespace ReLib.Tests;

/// <summary>Auth session resolution: pre-configured session → authenticator, with NO implicit
/// offline fallback. Offline play requires an explicitly registered authenticator.</summary>
public class AuthSessionResolutionTests
{
    private static AuthSession ValidSession(string username = "Player") => new()
    {
        Uuid = "00000000-0000-0000-0000-000000000000",
        Username = username,
        AccessToken = "token",
        UserType = "mojang",
    };

    [Fact]
    public async Task ResolveSession_NoSessionNoAuthenticator_ThrowsSessionResolutionException()
    {
        var client = ReLibClientFactory.Create(new ReLibConfig
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig(),
        });

        var act = () => client.ResolveSessionAsync();

        await act.Should().ThrowAsync<SessionResolutionException>();
    }

    [Fact]
    public async Task ResolveSession_ConfiguredSession_IsReturned()
    {
        var session = ValidSession("ConfiguredPlayer");
        var client = ReLibClientFactory.Create(new ReLibConfig
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig { Session = session },
        });

        var resolved = await client.ResolveSessionAsync();

        resolved.Should().BeSameAs(session);
    }

    [Fact]
    public async Task ResolveSession_AuthenticatorResult_IsReturned()
    {
        var session = ValidSession("AuthPlayer");
        var authenticator = Substitute.For<IAuthenticator>();
        authenticator.AuthenticateAsync(Arg.Any<AuthenticateMode>(), Arg.Any<CancellationToken>())
            .Returns(session);
        var client = ReLibClientFactory.Create(new ReLibConfig
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig { Authenticator = authenticator },
        });

        var resolved = await client.ResolveSessionAsync();

        resolved.Should().BeSameAs(session);
    }
}
