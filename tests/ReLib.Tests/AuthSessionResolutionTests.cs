using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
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
        var client = ReLibClientFactory.Create(new ReLibClientOptions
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
        var client = ReLibClientFactory.Create(new ReLibClientOptions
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
        var client = ReLibClientFactory.Create(new ReLibClientOptions
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig { Authenticator = authenticator },
        });

        var resolved = await client.ResolveSessionAsync();

        resolved.Should().BeSameAs(session);
    }

    [Fact]
    public async Task ResolveSession_ExpiredSilent_RefreshesWithoutPrompting()
    {
        var refreshed = ValidSession("RefreshedPlayer");
        var authenticator = Substitute.For<IAuthenticator>();
        authenticator.AuthenticateAsync(AuthenticateMode.Silent, Arg.Any<CancellationToken>())
            .ThrowsAsync(new AuthSessionUnavailableException("expired"));
        authenticator.AuthenticateAsync(AuthenticateMode.Refresh, Arg.Any<CancellationToken>())
            .Returns(refreshed);
        var client = ReLibClientFactory.Create(new ReLibClientOptions
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig { Authenticator = authenticator },
        });

        var resolved = await client.ResolveSessionAsync();

        resolved.Should().BeSameAs(refreshed);
        await authenticator.DidNotReceive().AuthenticateAsync(
            AuthenticateMode.Interactive, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResolveSession_AuthenticatorCancelled_PropagatesCancellation()
    {
        var authenticator = Substitute.For<IAuthenticator>();
        authenticator.AuthenticateAsync(Arg.Any<AuthenticateMode>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());
        var client = ReLibClientFactory.Create(new ReLibClientOptions
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig { Authenticator = authenticator },
        });

        var act = () => client.ResolveSessionAsync();

        // A user who closes the sign-in window must not be told "no session resolved" —
        // cancellation is not an authentication failure.
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task ResolveSession_AuthenticatorFails_CarriesCauseAsInnerException()
    {
        var boom = new InvalidOperationException("token endpoint unreachable");
        var authenticator = Substitute.For<IAuthenticator>();
        authenticator.AuthenticateAsync(AuthenticateMode.Silent, Arg.Any<CancellationToken>())
            .ThrowsAsync(boom);
        authenticator.AuthenticateAsync(AuthenticateMode.Interactive, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AuthSession>(null!));
        var client = ReLibClientFactory.Create(new ReLibClientOptions
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig { Authenticator = authenticator },
        });

        var act = () => client.ResolveSessionAsync();

        var thrown = (await act.Should().ThrowAsync<SessionResolutionException>()).Which;
        thrown.InnerException.Should().BeSameAs(boom);
    }

    [Fact]
    public async Task ResolveSession_BothAttemptsFail_AggregatesBothCauses()
    {
        var silentBoom = new InvalidOperationException("no cached token");
        var interactiveBoom = new InvalidOperationException("browser flow refused");
        var authenticator = Substitute.For<IAuthenticator>();
        authenticator.AuthenticateAsync(AuthenticateMode.Silent, Arg.Any<CancellationToken>())
            .ThrowsAsync(silentBoom);
        authenticator.AuthenticateAsync(AuthenticateMode.Interactive, Arg.Any<CancellationToken>())
            .ThrowsAsync(interactiveBoom);
        var client = ReLibClientFactory.Create(new ReLibClientOptions
        {
            Meta = new MetaConfig { Source = new InMemoryMetaSource() },
            Auth = new AuthConfig { Authenticator = authenticator },
        });

        var act = () => client.ResolveSessionAsync();

        var thrown = (await act.Should().ThrowAsync<SessionResolutionException>()).Which;
        thrown.InnerException.Should().BeOfType<AggregateException>()
            .Which.InnerExceptions.Should().Equal([silentBoom, interactiveBoom]);
    }
}
