using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using ReLib.Auth.Abstractions;
using ReLib.Auth.ElyBy.Json;

namespace ReLib.Auth.ElyBy.Tests;

public class ElyByAuthTests
{
    private static readonly JsonSerializerOptions SnakeCaseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    [Fact]
    public async Task AuthenticateAsync_DeviceCodeFlow_ReturnsSession()
    {
        var deviceCodeResp = new OAuthDeviceCodeResponse
        {
            UserCode = "ABC-123",
            DeviceCode = "dev-code-xxx",
            VerificationUri = "https://account.ely.by/code",
            ExpiresIn = 600,
            Interval = 5,
        };
        var tokenResp = new OAuthTokenResponse
        {
            TokenType = "Bearer",
            AccessToken = "oauth-token-123",
            RefreshToken = "refresh-token-456",
            ExpiresIn = 3600,
        };
        var profileResp = new ElyOAuthProfile
        {
            Id = 42,
            Username = "Player1",
            Uuid = "abc-def-ghi",
        };

        var handler = new QueuedMockHandler();
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/devicecode",
            JsonSerializer.Serialize(deviceCodeResp, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            JsonSerializer.Serialize(tokenResp, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/account/v1/info",
            JsonSerializer.Serialize(profileResp, SnakeCaseOptions));
        handler.QueueResponse("https://skinsystem.ely.by/profile/Player1",
            """{"id":"abc","name":"Player1","properties":[]}""");

        var http = new HttpClient(handler);
        var auth = new ElyByAuthenticator(http, "relauncher2");

        var session = await auth.AuthenticateAsync(AuthenticateMode.Interactive);

        session.Should().NotBeNull();
        session.Uuid.Should().Be("abc-def-ghi");
        session.Username.Should().Be("Player1");
        session.AccessToken.Should().Be("oauth-token-123");
        session.RefreshToken.Should().Be("refresh-token-456");
        session.UserType.Should().Be("elyby");
    }

    [Fact]
    public async Task AuthenticateAsync_WithPassword_ReturnsSession()
    {
        var handler = new QueuedMockHandler();

        var textures = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            """{"textures":{"SKIN":{"url":"https://textures.ely.by/skin.png","metadata":{"model":"slim"}}}}"""));
        var skinProfile = $$"""{"id":"p1","name":"Player1","properties":[{"name":"textures","value":"{{textures}}"}]}""";

        // Dashless UUID (authserver format) + JWT token carrying exp
        var authResponse = JsonSerializer.Serialize(new ElyByAuthResponse
        {
            AccessToken = MakeJwt(2_000_000_000),
            ClientToken = "client-token",
            SelectedProfile = new ElyByProfile
            {
                Id = "d3b07384d113edec49eaa6238ad5ff00",
                Name = "Player1",
            },
        }, SnakeCaseOptions);

        handler.QueueResponse("https://authserver.ely.by/auth/authenticate", authResponse);
        handler.QueueResponse("https://skinsystem.ely.by/profile/Player1", skinProfile);

        var auth = new ElyByAuthenticator(new HttpClient(handler), "relauncher2");
        var session = await auth.AuthenticateAsync("Player1", "secret123");

        session.Uuid.Should().Be("d3b07384-d113-edec-49ea-a6238ad5ff00");
        session.Username.Should().Be("Player1");
        session.AccessToken.Should().NotBeNullOrEmpty();
        session.SkinUrl.Should().Be("https://textures.ely.by/skin.png");
        session.SkinModel.Should().Be("slim");
        session.UserType.Should().Be("elyby");
        session.ExpiryUtc.Should().Be(DateTimeOffset.FromUnixTimeSeconds(2_000_000_000));
        // Password session is cached, so Silent mode reuses it
        (await auth.AuthenticateAsync(AuthenticateMode.Silent)).Should().BeSameAs(session);
    }

    [Fact]
    public async Task AuthenticateAsync_InvalidCredentials_Throws()
    {
        var handler = new QueuedMockHandler();
        handler.QueueResponse("https://authserver.ely.by/auth/authenticate",
            """{"error":"ForbiddenOperationException","errorMessage":"Invalid credentials. Invalid email or password."}""",
            HttpStatusCode.Unauthorized);

        var auth = new ElyByAuthenticator(new HttpClient(handler), "relauncher2");
        var act = async () => await auth.AuthenticateAsync("Player1", "wrong-password");

        var ex = await act.Should().ThrowAsync<ElyByAuthException>();
        ex.WithMessage("Invalid credentials. Invalid email or password.");
    }

    [Fact]
    public async Task AuthenticateAsync_TwoFactor_ThrowsTwoFactorRequired()
    {
        var handler = new QueuedMockHandler();
        handler.QueueResponse("https://authserver.ely.by/auth/authenticate",
            """{"error":"ForbiddenOperationException","errorMessage":"Account protected with two factor auth."}""",
            HttpStatusCode.Unauthorized);

        var auth = new ElyByAuthenticator(new HttpClient(handler), "relauncher2");
        var act = async () => await auth.AuthenticateAsync("Player1", "secret123");

        await act.Should().ThrowAsync<ElyByTwoFactorRequiredException>();
    }

    [Fact]
    public async Task AuthenticateAsync_TwoFactor_RetryWithTotpSucceeds()
    {
        var handler = new QueuedMockHandler();
        // First attempt: 2FA required
        handler.QueueResponse("https://authserver.ely.by/auth/authenticate",
            """{"error":"ForbiddenOperationException","errorMessage":"Account protected with two factor auth."}""",
            HttpStatusCode.Unauthorized);
        // Retry with password:TOTP succeeds
        handler.QueueResponse("https://authserver.ely.by/auth/authenticate",
            JsonSerializer.Serialize(new ElyByAuthResponse
            {
                AccessToken = "tok-123",
                ClientToken = "client-token",
                SelectedProfile = new ElyByProfile
                {
                    Id = "d3b07384d113edec49eaa6238ad5ff00",
                    Name = "Player1",
                },
            }, SnakeCaseOptions));
        handler.QueueResponse("https://skinsystem.ely.by/profile/Player1",
            """{"id":"p1","name":"Player1","properties":[]}""");

        var auth = new ElyByAuthenticator(new HttpClient(handler), "relauncher2");

        AuthSession? session = null;
        try
        {
            await auth.AuthenticateAsync("Player1", "secret123");
        }
        catch (ElyByTwoFactorRequiredException)
        {
            session = await auth.AuthenticateAsync("Player1", "secret123:654321");
        }

        session.Should().NotBeNull();
        session!.Username.Should().Be("Player1");
    }

    private static string MakeJwt(long expSeconds)
    {
        var header = Convert.ToBase64String("{\"alg\":\"none\"}"u8)
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new { exp = expSeconds }))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{header}.{payload}.sig";
    }

    [Fact]
    public async Task HasValidSessionAsync_AfterLogin_ReturnsTrue()
    {
        var deviceCodeResp = new OAuthDeviceCodeResponse
        {
            UserCode = "ABC-123",
            DeviceCode = "dev-code-xxx",
            VerificationUri = "https://account.ely.by/code",
            ExpiresIn = 600,
            Interval = 5,
        };
        var tokenResp = new OAuthTokenResponse
        {
            TokenType = "Bearer",
            AccessToken = "oauth-token-123",
            RefreshToken = "refresh-token-456",
            ExpiresIn = 3600,
        };
        var profileResp = new ElyOAuthProfile
        {
            Id = 42,
            Username = "Player1",
            Uuid = "abc-def-ghi",
        };

        var handler = new QueuedMockHandler();
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/devicecode",
            JsonSerializer.Serialize(deviceCodeResp, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            JsonSerializer.Serialize(tokenResp, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/account/v1/info",
            JsonSerializer.Serialize(profileResp, SnakeCaseOptions));
        handler.QueueResponse("https://skinsystem.ely.by/profile/Player1",
            """{"id":"abc","name":"Player1","properties":[]}""");

        var http = new HttpClient(handler);
        var auth = new ElyByAuthenticator(http, "relauncher2");

        await auth.AuthenticateAsync(AuthenticateMode.Interactive);
        var valid = await auth.HasValidSessionAsync();

        valid.Should().BeTrue();
    }

    [Fact]
    public async Task LogoutAsync_ClearsSession()
    {
        var handler = new QueuedMockHandler();
        var http = new HttpClient(handler);
        var auth = new ElyByAuthenticator(http, "relauncher2");

        await auth.LogoutAsync();
        var valid = await auth.HasValidSessionAsync();

        valid.Should().BeFalse();
    }

    [Fact]
    public async Task SilentMode_UsesCachedSession()
    {
        var handler = new QueuedMockHandler();
        var http = new HttpClient(handler);
        var auth = new ElyByAuthenticator(http, "relauncher2");

        var deviceCodeResp = new OAuthDeviceCodeResponse
        {
            UserCode = "ABC-123",
            DeviceCode = "dev-code-xxx",
            VerificationUri = "https://account.ely.by/code",
            ExpiresIn = 600,
            Interval = 5,
        };
        var tokenResp = new OAuthTokenResponse { AccessToken = "tok", ExpiresIn = 3600 };
        var profileResp = new ElyOAuthProfile { Id = 1, Username = "P", Uuid = "u-1" };

        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/devicecode",
            JsonSerializer.Serialize(deviceCodeResp, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            JsonSerializer.Serialize(tokenResp, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/account/v1/info",
            JsonSerializer.Serialize(profileResp, SnakeCaseOptions));
        handler.QueueResponse("https://skinsystem.ely.by/profile/P",
            """{"id":"u","name":"P","properties":[]}""");

        await auth.AuthenticateAsync(AuthenticateMode.Interactive);

        var session = await auth.AuthenticateAsync(AuthenticateMode.Silent);
        session.Should().NotBeNull();
        session.Username.Should().Be("P");
    }

    [Fact]
    public async Task SilentMode_WithoutCache_ThrowsWithoutRequestOrCallback()
    {
        var handler = new QueuedMockHandler();
        var callbackInvoked = false;
        var auth = new ElyByAuthenticator(new HttpClient(handler), "relauncher2",
            callback: (_, _) => callbackInvoked = true);

        var act = () => auth.AuthenticateAsync(AuthenticateMode.Silent);

        await act.Should().ThrowAsync<AuthSessionUnavailableException>();
        callbackInvoked.Should().BeFalse();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task RefreshMode_WithoutCache_ThrowsWithoutCallback()
    {
        var callbackInvoked = false;
        var auth = new ElyByAuthenticator(new HttpClient(new QueuedMockHandler()), "relauncher2",
            callback: (_, _) => callbackInvoked = true);

        var act = () => auth.AuthenticateAsync(AuthenticateMode.Refresh);

        await act.Should().ThrowAsync<AuthRefreshUnavailableException>();
        callbackInvoked.Should().BeFalse();
    }

    [Fact]
    public async Task RefreshMode_UsesRefreshGrantAndSkipsCallback()
    {
        var handler = new QueuedMockHandler();
        QueueDeviceFlow(handler, "token-1", "refresh-1");
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            JsonSerializer.Serialize(new OAuthTokenResponse
            {
                AccessToken = "token-2",
                RefreshToken = "refresh-2",
                ExpiresIn = 3600,
            }, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/account/v1/info",
            JsonSerializer.Serialize(new ElyOAuthProfile
            {
                Id = 1,
                Username = "P",
                Uuid = "u-1",
            }, SnakeCaseOptions));
        handler.QueueResponse("https://skinsystem.ely.by/profile/P",
            """{"id":"u","name":"P","properties":[]}""");
        var callbackCount = 0;
        var auth = new ElyByAuthenticator(new HttpClient(handler), "relauncher2",
            callback: (_, _) => callbackCount++);

        await auth.AuthenticateAsync(AuthenticateMode.Interactive);
        var refreshed = await auth.AuthenticateAsync(AuthenticateMode.Refresh);

        callbackCount.Should().Be(1);
        refreshed.RefreshToken.Should().Be("refresh-2");
        handler.RequestBodies.Last().Should().Contain("grant_type=refresh_token")
            .And.Contain("refresh_token=refresh-1");
    }

    [Fact]
    public async Task DeviceCodePolling_PendingThenSlowDown_UsesAdjustedDelay()
    {
        var handler = new QueuedMockHandler();
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/devicecode",
            JsonSerializer.Serialize(new OAuthDeviceCodeResponse
            {
                UserCode = "code",
                DeviceCode = "device",
                VerificationUri = "https://account.ely.by/code",
                ExpiresIn = 60,
                Interval = 1,
            }, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            """{"error":"authorization_pending"}""", HttpStatusCode.BadRequest);
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            """{"error":"slow_down"}""", HttpStatusCode.BadRequest);
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            """{"access_token":"token","refresh_token":"refresh","expires_in":3600}""");
        handler.QueueResponse("https://account.ely.by/api/account/v1/info",
            """{"id":1,"username":"P","uuid":"u-1"}""");
        handler.QueueResponse("https://skinsystem.ely.by/profile/P",
            """{"id":"u","name":"P","properties":[]}""");
        var delays = new List<TimeSpan>();
        var auth = new ElyByAuthenticator(
            new HttpClient(handler), "relauncher2", null,
            (delay, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                delays.Add(delay);
                return Task.CompletedTask;
            });

        await auth.AuthenticateAsync(AuthenticateMode.Interactive);

        delays.Should().Equal(
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task DeviceCodePolling_CallerCancellation_Propagates()
    {
        var handler = new QueuedMockHandler();
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/devicecode",
            """{"user_code":"code","device_code":"device","verification_uri":"uri","expires_in":60,"interval":1}""");
        using var cts = new CancellationTokenSource();
        var auth = new ElyByAuthenticator(
            new HttpClient(handler), "relauncher2", null,
            (_, ct) => Task.FromCanceled(ct));
        cts.Cancel();

        var act = () => auth.AuthenticateAsync(AuthenticateMode.Interactive, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static void QueueDeviceFlow(
        QueuedMockHandler handler, string accessToken, string refreshToken)
    {
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/devicecode",
            JsonSerializer.Serialize(new OAuthDeviceCodeResponse
            {
                UserCode = "ABC-123",
                DeviceCode = "dev-code-xxx",
                VerificationUri = "https://account.ely.by/code",
                ExpiresIn = 600,
                Interval = 0,
            }, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/oauth2/v1/token",
            JsonSerializer.Serialize(new OAuthTokenResponse
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                ExpiresIn = 3600,
            }, SnakeCaseOptions));
        handler.QueueResponse("https://account.ely.by/api/account/v1/info",
            JsonSerializer.Serialize(new ElyOAuthProfile
            {
                Id = 1,
                Username = "P",
                Uuid = "u-1",
            }, SnakeCaseOptions));
        handler.QueueResponse("https://skinsystem.ely.by/profile/P",
            """{"id":"u","name":"P","properties":[]}""");
    }

    private sealed class QueuedMockHandler : HttpMessageHandler
    {
        private readonly Queue<(string url, string responseBody, HttpStatusCode status)> _queue = new();

        public List<string> Requests { get; } = [];
        public List<string> RequestBodies { get; } = [];

        public void QueueResponse(string url, string responseBody, HttpStatusCode status = HttpStatusCode.OK)
        {
            _queue.Enqueue((url, responseBody, status));
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? "";
            Requests.Add(url);
            if (request.Content != null)
                RequestBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));

            if (_queue.TryDequeue(out var expected) && url == expected.url)
            {
                return new HttpResponseMessage(expected.status)
                {
                    Content = new StringContent(expected.responseBody),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }
}
