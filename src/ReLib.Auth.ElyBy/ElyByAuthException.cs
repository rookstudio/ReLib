using ReLib.Auth.Abstractions;

namespace ReLib.Auth.ElyBy;

/// <summary>Exception specific to Ely.by authentication failures.</summary>
public class ElyByAuthException : AuthenticationException
{
    /// <param name="message">Error message.</param>
    public ElyByAuthException(string message) : base(message) { }

    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public ElyByAuthException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Thrown when the account is protected by two-factor authentication.
/// Retry the password flow with <c>password + ":" + totpCode</c> as the password.</summary>
public sealed class ElyByTwoFactorRequiredException : ElyByAuthException
{
    /// <param name="message">Server-provided error message.</param>
    public ElyByTwoFactorRequiredException(string message) : base(message) { }
}
