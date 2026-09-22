using System.Security.Cryptography;
using System.Text;
using ReLib.Auth.Abstractions;

namespace ReLib.Auth.Offline;

/// <summary>Offline (cracked) authentication. Generates a deterministic
/// Minecraft-style offline session without any network calls.</summary>
public sealed class OfflineAuthenticator : IAuthenticator
{
    private readonly string _username;
    private readonly Guid _uuid;
    private AuthSession? _cachedSession;

    /// <summary>Create an offline authenticator with a player name.</summary>
    /// <param name="username">Minecraft player name to use.</param>
    /// <param name="uuid">Optional explicit UUID. If null, a deterministic
    /// v3 UUID is generated from <c>"OfflinePlayer:" + username</c>
    /// (the standard Minecraft approach).</param>
    public OfflineAuthenticator(string username, Guid? uuid = null)
    {
        ArgumentNullException.ThrowIfNull(username);
        if (username.Length == 0)
            throw new ArgumentException("Username cannot be empty.", nameof(username));

        _username = username;
        _uuid = uuid ?? CreateOfflineUuid(username);
    }

    /// <summary>Produce an offline session for the configured player. Silent mode only returns
    /// an existing valid session. Interactive and refresh modes locally regenerate the same
    /// deterministic offline identity; refresh performs no OAuth or network operation.</summary>
    public Task<AuthSession> AuthenticateAsync(
        AuthenticateMode mode = AuthenticateMode.Interactive,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (mode == AuthenticateMode.Silent)
        {
            if (_cachedSession?.IsValid == true)
                return Task.FromResult(_cachedSession);
            throw new AuthSessionUnavailableException(
                "No cached offline session is available for silent authentication.");
        }

        if (mode is not AuthenticateMode.Interactive and not AuthenticateMode.Refresh)
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown authentication mode.");

        var session = new AuthSession
        {
            Uuid = _uuid.ToString("D"),
            Username = _username,
            AccessToken = "offline",
            UserType = "mojang",
        };

        _cachedSession = session;
        return Task.FromResult(session);
    }

    /// <summary>Drop the cached session.</summary>
    public Task LogoutAsync(CancellationToken ct = default)
    {
        _cachedSession = null;
        return Task.CompletedTask;
    }

    /// <summary>Whether a valid session is cached.</summary>
    public Task<bool> HasValidSessionAsync(CancellationToken ct = default)
    {
        return Task.FromResult(_cachedSession?.IsValid == true);
    }

    /// <summary>Generate a deterministic UUID v3 from an offline player name,
    /// matching Java's <c>UUID.nameUUIDFromBytes("OfflinePlayer:&lt;name&gt;".getBytes(UTF_8))</c>.
    ///
    /// NOTE: Must use the explicit <c>Guid(int, short, short, byte[])</c> constructor
    /// rather than <c>Guid(byte[])</c> because .NET stores the first three fields
    /// in little-endian, while Java uses big-endian throughout.</summary>
    public static Guid CreateOfflineUuid(string username)
    {
        var bytes = Encoding.UTF8.GetBytes("OfflinePlayer:" + username);
        var hash = MD5.HashData(bytes);

        // Set version bits to 3 (name-based, MD5) — RFC 4122 §4.1.3
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        // Set variant bits to RFC 4122 (1 0 x x) — RFC 4122 §4.1.1
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);

        // Read big-endian ulong from first 8 bytes (matching Java's mostSigBits)
        var a = (hash[0] << 24) | (hash[1] << 16) | (hash[2] << 8) | hash[3];
        var b = (short)((hash[4] << 8) | hash[5]);
        var c = (short)((hash[6] << 8) | hash[7]);
        return new Guid(a, b, c, hash[8..16]);
    }
}
