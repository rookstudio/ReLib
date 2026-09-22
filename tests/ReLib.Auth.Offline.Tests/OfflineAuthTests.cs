using FluentAssertions;
using ReLib.Auth.Abstractions;

namespace ReLib.Auth.Offline.Tests;

public class OfflineAuthTests
{
    [Fact]
    public async Task AuthenticateAsync_ReturnsSessionWithCorrectValues()
    {
        var auth = new OfflineAuthenticator("Steve");

        var session = await auth.AuthenticateAsync();

        session.Should().NotBeNull();
        session.Username.Should().Be("Steve");
        session.AccessToken.Should().Be("offline");
        session.UserType.Should().Be("mojang");
    }

    [Fact]
    public async Task AuthenticateAsync_UuidIsDeterministic()
    {
        var auth1 = new OfflineAuthenticator("Steve");
        var auth2 = new OfflineAuthenticator("Steve");

        var s1 = await auth1.AuthenticateAsync();
        var s2 = await auth2.AuthenticateAsync();

        s1.Uuid.Should().Be(s2.Uuid);
    }

    [Fact]
    public async Task AuthenticateAsync_DifferentUsernames_DifferentUuids()
    {
        var auth1 = new OfflineAuthenticator("Steve");
        var auth2 = new OfflineAuthenticator("Alex");

        var s1 = await auth1.AuthenticateAsync();
        var s2 = await auth2.AuthenticateAsync();

        s1.Uuid.Should().NotBe(s2.Uuid);
    }

    [Fact]
    public async Task AuthenticateAsync_UuidHasStandardFormat()
    {
        var auth = new OfflineAuthenticator("Player");

        var session = await auth.AuthenticateAsync();

        // Standard Minecraft offline UUID for "Player" — verified against
        // Java's UUID.nameUUIDFromBytes("OfflinePlayer:Player".getBytes(UTF_8))
        session.Uuid.Should().Be("a01e3843-e521-3998-958a-f459800e4d11");
    }

    [Fact]
    public async Task AuthenticateAsync_UuidFormatWithDashes()
    {
        var auth = new OfflineAuthenticator("TestPlayer");

        var session = await auth.AuthenticateAsync();

        // Should be in 8-4-4-4-12 format
        Guid.TryParse(session.Uuid, out _).Should().BeTrue();
        session.Uuid.Count(c => c == '-').Should().Be(4);
    }

    [Fact]
    public async Task AuthenticateAsync_ExplicitUuid_IsUsed()
    {
        var explicitUuid = Guid.Parse("12345678-1234-1234-1234-123456789abc");
        var auth = new OfflineAuthenticator("Steve", explicitUuid);

        var session = await auth.AuthenticateAsync();

        session.Uuid.Should().Be(explicitUuid.ToString("D"));
    }

    [Fact]
    public async Task HasValidSessionAsync_AfterAuthenticate_ReturnsTrue()
    {
        var auth = new OfflineAuthenticator("Steve");

        await auth.AuthenticateAsync();
        var valid = await auth.HasValidSessionAsync();

        valid.Should().BeTrue();
    }

    [Fact]
    public async Task HasValidSessionAsync_BeforeAuthenticate_ReturnsFalse()
    {
        var auth = new OfflineAuthenticator("Steve");

        var valid = await auth.HasValidSessionAsync();

        valid.Should().BeFalse();
    }

    [Fact]
    public async Task LogoutAsync_ClearsSession()
    {
        var auth = new OfflineAuthenticator("Steve");

        await auth.AuthenticateAsync();
        await auth.LogoutAsync();
        var valid = await auth.HasValidSessionAsync();

        valid.Should().BeFalse();
    }

    [Fact]
    public async Task SilentMode_ReturnsCachedSession()
    {
        var auth = new OfflineAuthenticator("Steve");

        var first = await auth.AuthenticateAsync();
        var second = await auth.AuthenticateAsync(AuthenticateMode.Silent);

        second.Should().BeSameAs(first);
    }

    [Fact]
    public async Task SilentMode_WithoutCachedSession_ThrowsTypedFailure()
    {
        var auth = new OfflineAuthenticator("Steve");

        var act = () => auth.AuthenticateAsync(AuthenticateMode.Silent);

        await act.Should().ThrowAsync<AuthSessionUnavailableException>();
    }

    [Fact]
    public async Task RefreshMode_RegeneratesLocalSessionWithoutNetworkSemantics()
    {
        var auth = new OfflineAuthenticator("Steve");

        var session = await auth.AuthenticateAsync(AuthenticateMode.Refresh);

        session.Username.Should().Be("Steve");
        session.AccessToken.Should().Be("offline");
    }

    [Fact]
    public void Constructor_EmptyUsername_Throws()
    {
        var act = () => new OfflineAuthenticator("");

        act.Should().Throw<ArgumentException>().WithParameterName("username");
    }

    [Fact]
    public void Constructor_NullUsername_Throws()
    {
        // ReSharper disable once AssignNullToNotNullAttribute
        var act = () => new OfflineAuthenticator(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task LogoutAsync_AfterLogout_AuthStillWorks()
    {
        var auth = new OfflineAuthenticator("Steve");

        await auth.LogoutAsync();
        var session = await auth.AuthenticateAsync();

        session.Should().NotBeNull();
        session.Username.Should().Be("Steve");
    }

    [Fact]
    public void CreateOfflineUuid_KnownValues()
    {
        // Values verified against Java's UUID.nameUUIDFromBytes("OfflinePlayer:<name>".getBytes(UTF_8))
        OfflineAuthenticator.CreateOfflineUuid("Player")
            .ToString("D").Should().Be("a01e3843-e521-3998-958a-f459800e4d11");

        OfflineAuthenticator.CreateOfflineUuid("Steve")
            .ToString("D").Should().Be("5627dd98-e6be-3c21-b8a8-e92344183641");
    }
}
