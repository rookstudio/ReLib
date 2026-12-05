using System.Net;
using System.Text.Json;
using FluentAssertions;
using ReLib.Auth.Abstractions;
using ReLib.Auth.Microsoft.DeviceCodeFlow;
using ReLib.Auth.Microsoft.Json;
using ReLib.Auth.Microsoft.XboxLive;

namespace ReLib.Auth.Microsoft.Tests;

public class MicrosoftAuthTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public async Task AuthenticateAsync_DeviceCodeStep_SendsCorrectPayload()
    {
        var deviceCodeResponse = new DeviceCodeResponse
        {
            UserCode = "ABC123",
            DeviceCode = "dev123",
            VerificationUri = "https://microsoft.com/devicelogin",
            ExpiresIn = 900,
            Interval = 5,
        };

        var handler = new MockHttpHandler(
            ("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode",
             JsonSerializer.Serialize(deviceCodeResponse)),
            ("https://login.microsoftonline.com/consumers/oauth2/v2.0/token",
             JsonSerializer.Serialize(new TokenResponse { AccessToken = "msa_token", ExpiresIn = 3600 })),
            ("https://user.auth.xboxlive.com/user/authenticate",
             JsonSerializer.Serialize(new XboxAuthResponse { Token = "xbl_token" })),
            ("https://xsts.auth.xboxlive.com/xsts/authorize",
             JsonSerializer.Serialize(new XstsAuthResponse
             {
                 Token = "xsts_token",
                 DisplayClaims = new XstsDisplayClaims
                 {
                     Xui = [new XboxUserInfo { Uhs = "user_hash" }]
                 }
             })),
            ("https://api.minecraftservices.com/authentication/login_with_xbox",
             JsonSerializer.Serialize(new MinecraftAuthResponse { AccessToken = "mc_token", ExpiresIn = 86400 })),
            ("https://api.minecraftservices.com/minecraft/profile",
             JsonSerializer.Serialize(new MinecraftProfileResponse { Id = "abc-def", Name = "Player1" }))
        );

        var http = new HttpClient(handler);
        var callbackInvoked = false;
        var auth = new MicrosoftAuthenticator(http, "test-client-id",
            callback: (code, uri) => { callbackInvoked = true; });

        var session = await auth.AuthenticateAsync(AuthenticateMode.Interactive);

        callbackInvoked.Should().BeTrue();
        session.Should().NotBeNull();
        session.Uuid.Should().Be("abc-def");
        session.Username.Should().Be("Player1");
        session.AccessToken.Should().Be("mc_token");
        session.UserType.Should().Be("msa");

        // Protocol wire formats: RpsTicket must carry the "d=" prefix and the Minecraft
        // identity token the XSTS user hash — both are mandatory, rejected without them.
        handler.RequestBodies["https://user.auth.xboxlive.com/user/authenticate"]
            .Should().Contain("d=msa_token");
        handler.RequestBodies["https://api.minecraftservices.com/authentication/login_with_xbox"]
            .Should().Contain("XBL3.0 x=user_hash;xsts_token");
    }

    [Fact]
    public async Task AuthenticateAsync_SilentWithoutCache_ThrowsWithoutRequestOrCallback()
    {
        var handler = new MockHttpHandler();
        var callbackInvoked = false;
        var auth = new MicrosoftAuthenticator(new HttpClient(handler), "test-client-id",
            callback: (_, _) => callbackInvoked = true);

        var act = () => auth.AuthenticateAsync(AuthenticateMode.Silent);

        await act.Should().ThrowAsync<AuthSessionUnavailableException>();
        callbackInvoked.Should().BeFalse();
        handler.RequestBodies.Should().BeEmpty();
    }

    [Fact]
    public async Task AuthenticateAsync_RefreshWithoutSession_ThrowsWithoutCallback()
    {
        var callbackInvoked = false;
        var auth = new MicrosoftAuthenticator(new HttpClient(new MockHttpHandler()), "test-client-id",
            callback: (_, _) => callbackInvoked = true);

        var act = () => auth.AuthenticateAsync(AuthenticateMode.Refresh);

        await act.Should().ThrowAsync<AuthRefreshUnavailableException>();
        callbackInvoked.Should().BeFalse();
    }

    [Fact]
    public async Task AuthenticateAsync_Refresh_UsesRefreshGrantAndSkipsCallback()
    {
        var handler = CreateFullAuthHandler(
            new TokenResponse { AccessToken = "initial_msa", RefreshToken = "refresh-1", ExpiresIn = 3600 },
            new TokenResponse { AccessToken = "refreshed_msa", RefreshToken = "refresh-2", ExpiresIn = 3600 });
        var callbackCount = 0;
        var auth = new MicrosoftAuthenticator(new HttpClient(handler), "test-client-id",
            callback: (_, _) => callbackCount++);

        await auth.AuthenticateAsync(AuthenticateMode.Interactive);
        var refreshed = await auth.AuthenticateAsync(AuthenticateMode.Refresh);

        callbackCount.Should().Be(1);
        refreshed.RefreshToken.Should().Be("refresh-2");
        handler.RequestBodies["https://login.microsoftonline.com/consumers/oauth2/v2.0/token"]
            .Should().Contain("grant_type=refresh_token")
            .And.Contain("refresh_token=refresh-1");
    }

    [Fact]
    public async Task RestoreSessionAsync_ValidSession_IsAvailableToSilentAuthentication()
    {
        var restored = RestoredSession(DateTimeOffset.UtcNow.AddHours(1));
        var handler = new MockHttpHandler();
        var callbackInvoked = false;
        var auth = new MicrosoftAuthenticator(new HttpClient(handler), "test-client-id",
            callback: (_, _) => callbackInvoked = true);

        await auth.RestoreSessionAsync(restored);
        var session = await auth.AuthenticateAsync(AuthenticateMode.Silent);

        session.Should().BeSameAs(restored);
        callbackInvoked.Should().BeFalse();
        handler.RequestBodies.Should().BeEmpty();
    }

    [Fact]
    public async Task RestoreSessionAsync_ExpiredSession_RefreshesWithoutCallback()
    {
        var handler = CreateFullAuthHandler(
            new TokenResponse { AccessToken = "refreshed_msa", RefreshToken = "refresh-2", ExpiresIn = 3600 });
        var callbackInvoked = false;
        var auth = new MicrosoftAuthenticator(new HttpClient(handler), "test-client-id",
            callback: (_, _) => callbackInvoked = true);
        await auth.RestoreSessionAsync(RestoredSession(DateTimeOffset.UtcNow.AddHours(-1)));

        var refreshed = await auth.AuthenticateAsync(AuthenticateMode.Refresh);

        callbackInvoked.Should().BeFalse();
        refreshed.RefreshToken.Should().Be("refresh-2");
        handler.RequestBodies["https://login.microsoftonline.com/consumers/oauth2/v2.0/token"]
            .Should().Contain("grant_type=refresh_token")
            .And.Contain("refresh_token=refresh-1");
    }

    [Theory]
    [InlineData("elyby", "uuid", "Player", "access")]
    [InlineData("msa", "", "Player", "access")]
    [InlineData("msa", "uuid", "", "access")]
    [InlineData("msa", "uuid", "Player", "")]
    public async Task RestoreSessionAsync_InvalidSession_IsRefused(
        string userType, string uuid, string username, string accessToken)
    {
        var auth = new MicrosoftAuthenticator(new HttpClient(new MockHttpHandler()), "test-client-id");
        var session = RestoredSession(DateTimeOffset.UtcNow.AddHours(1)) with
        {
            UserType = userType,
            Uuid = uuid,
            Username = username,
            AccessToken = accessToken,
        };

        var act = () => auth.RestoreSessionAsync(session);

        await act.Should().ThrowAsync<ArgumentException>();
        (await auth.HasValidSessionAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task RestoreSessionAsync_CallerCancellation_PropagatesWithoutCaching()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var auth = new MicrosoftAuthenticator(new HttpClient(new MockHttpHandler()), "test-client-id");

        var act = () => auth.RestoreSessionAsync(
            RestoredSession(DateTimeOffset.UtcNow.AddHours(1)), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        (await auth.HasValidSessionAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task PollForTokenAsync_PendingThenSlowDown_UsesAdjustedDelay()
    {
        var delays = new List<TimeSpan>();
        var handler = new StatusMockHttpHandler(
            (HttpStatusCode.BadRequest, """{"error":"authorization_pending"}"""),
            (HttpStatusCode.BadRequest, """{"error":"slow_down"}"""),
            (HttpStatusCode.OK, """{"access_token":"msa","expires_in":3600}"""));
        var client = new DeviceCodeFlowClient(
            new HttpClient(handler), null,
            (delay, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                delays.Add(delay);
                return Task.CompletedTask;
            });

        var token = await client.PollForTokenAsync("client", "device", 60, 1);

        token.AccessToken.Should().Be("msa");
        delays.Should().Equal(
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task PollForTokenAsync_TransientHttpFailure_Retries()
    {
        var attempts = 0;
        var client = new DeviceCodeFlowClient(
            new HttpClient(new DelegateHandler(_ =>
            {
                attempts++;
                return attempts == 1
                    ? throw new HttpRequestException("transient")
                    : new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"access_token":"msa","expires_in":3600}"""),
                    };
            })), null, (_, _) => Task.CompletedTask);

        var token = await client.PollForTokenAsync("client", "device", 60, 1);

        token.AccessToken.Should().Be("msa");
        attempts.Should().Be(2);
    }

    [Fact]
    public async Task PollForTokenAsync_CallerCancellation_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var client = new DeviceCodeFlowClient(
            new HttpClient(new MockHttpHandler()), null,
            (_, ct) => Task.FromCanceled(ct));

        var act = () => client.PollForTokenAsync("client", "device", 60, 1, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task HasValidSessionAsync_WithNoSession_ReturnsFalse()
    {
        var handler = new MockHttpHandler();
        var http = new HttpClient(handler);
        var auth = new MicrosoftAuthenticator(http, "test-client-id");

        var valid = await auth.HasValidSessionAsync();

        valid.Should().BeFalse();
    }

    [Fact]
    public async Task LogoutAsync_ClearsSession()
    {
        var handler = new MockHttpHandler();
        var http = new HttpClient(handler);
        var auth = new MicrosoftAuthenticator(http, "test-client-id");

        await auth.LogoutAsync();

        var valid = await auth.HasValidSessionAsync();
        valid.Should().BeFalse();
    }

    [Fact]
    public async Task XboxLiveTokenExchanger_AuthenticateWithXboxAsync_SendsCorrectRequest()
    {
        var handler = new MockHttpHandler(
            ("https://user.auth.xboxlive.com/user/authenticate",
             JsonSerializer.Serialize(new XboxAuthResponse
             {
                 Token = "xbl_token",
                 DisplayClaims = new XboxDisplayClaims
                 {
                     Xui = [new XboxUserInfo { Uhs = "user_hash" }]
                 }
             }))
        );
        var http = new HttpClient(handler);
        var exchanger = new XboxLiveTokenExchanger(http);

        var result = await exchanger.AuthenticateWithXboxAsync("msa_token");

        result.Should().NotBeNull();
        result.Token.Should().Be("xbl_token");
        result.DisplayClaims.Should().NotBeNull();
        var xui = result.DisplayClaims!.Xui!;
        xui.Should().HaveCount(1);
        xui[0].Uhs.Should().Be("user_hash");
    }

    private static AuthSession RestoredSession(DateTimeOffset expiryUtc)
    {
        return new AuthSession
        {
            Uuid = "uuid",
            Username = "Player",
            AccessToken = "access",
            RefreshToken = "refresh-1",
            UserType = "msa",
            ExpiryUtc = expiryUtc,
        };
    }

    private static MockHttpHandler CreateFullAuthHandler(params TokenResponse[] tokenResponses)
    {
        var responses = new List<(string Url, string ResponseBody)>
        {
            ("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode",
                JsonSerializer.Serialize(new DeviceCodeResponse
                {
                    UserCode = "ABC123",
                    DeviceCode = "dev123",
                    VerificationUri = "https://microsoft.com/devicelogin",
                    ExpiresIn = 900,
                    Interval = 0,
                })),
        };
        responses.AddRange(tokenResponses.Select(token =>
            ("https://login.microsoftonline.com/consumers/oauth2/v2.0/token",
                JsonSerializer.Serialize(token))));
        for (var i = 0; i < tokenResponses.Length; i++)
        {
            responses.Add(("https://user.auth.xboxlive.com/user/authenticate",
                JsonSerializer.Serialize(new XboxAuthResponse { Token = $"xbl-{i}" })));
            responses.Add(("https://xsts.auth.xboxlive.com/xsts/authorize",
                JsonSerializer.Serialize(new XstsAuthResponse
                {
                    Token = $"xsts-{i}",
                    DisplayClaims = new XstsDisplayClaims
                    {
                        Xui = [new XboxUserInfo { Uhs = "user-hash" }],
                    },
                })));
            responses.Add(("https://api.minecraftservices.com/authentication/login_with_xbox",
                JsonSerializer.Serialize(new MinecraftAuthResponse
                {
                    AccessToken = $"minecraft-{i}",
                    ExpiresIn = 86400,
                })));
            responses.Add(("https://api.minecraftservices.com/minecraft/profile",
                JsonSerializer.Serialize(new MinecraftProfileResponse
                {
                    Id = "abc-def",
                    Name = "Player1",
                })));
        }
        return new MockHttpHandler(responses.ToArray());
    }

    private sealed class StatusMockHttpHandler(
        params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _responses = new(responses);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = _responses.Dequeue();
            return Task.FromResult(new HttpResponseMessage(response.Status)
            {
                Content = new StringContent(response.Body),
            });
        }
    }

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(send(request));
        }
    }

    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, Queue<string>> _responses = new();

        /// <summary>Request bodies captured per URL, for wire-format assertions.</summary>
        public Dictionary<string, string> RequestBodies { get; } = new();

        public MockHttpHandler(params (string Url, string ResponseBody)[] responses)
        {
            foreach (var (url, body) in responses)
            {
                if (!_responses.TryGetValue(url, out var queue))
                {
                    queue = new Queue<string>();
                    _responses[url] = queue;
                }
                queue.Enqueue(body);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? "";
            if (request.Content != null)
            {
                var requestBody = await request.Content.ReadAsStringAsync(cancellationToken);
                RequestBodies[url] = requestBody;
            }

            if (_responses.TryGetValue(url, out var bodies) && bodies.TryDequeue(out var body))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body),
                    RequestMessage = request,
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                RequestMessage = request,
            };
        }
    }
}
