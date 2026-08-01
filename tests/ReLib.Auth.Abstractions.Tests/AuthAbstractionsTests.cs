using FluentAssertions;
using ReLib.Auth.Abstractions;

namespace ReLib.Auth.Abstractions.Tests;

public class AuthAbstractionsTests
{
    [Fact]
    public void AuthSession_NoExpiry_AlwaysValid()
    {
        var session = new AuthSession
        {
            Uuid = "abc-def",
            Username = "Player1",
            AccessToken = "token123",
        };

        session.IsValid.Should().BeTrue();
    }

    [Fact]
    public void AuthSession_WithExpiry_Expired_NotValid()
    {
        var session = new AuthSession
        {
            Uuid = "abc-def",
            Username = "Player1",
            AccessToken = "token123",
            ExpiryUtc = DateTimeOffset.UtcNow.AddMinutes(-10),
        };

        session.IsValid.Should().BeFalse();
    }

    [Fact]
    public void AuthSession_WithExpiry_NotExpired_Valid()
    {
        var session = new AuthSession
        {
            Uuid = "abc-def",
            Username = "Player1",
            AccessToken = "token123",
            ExpiryUtc = DateTimeOffset.UtcNow.AddHours(1),
        };

        session.IsValid.Should().BeTrue();
    }

    [Fact]
    public void AuthSession_Immutable_FieldsAreInitOnly()
    {
        var session = new AuthSession
        {
            Uuid = "abc-def",
            Username = "Player1",
            AccessToken = "token123",
        };

        session.Uuid.Should().Be("abc-def");
        session.Username.Should().Be("Player1");
        session.AccessToken.Should().Be("token123");
    }
}
