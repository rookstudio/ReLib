namespace ReLib.Auth.Abstractions;

/// <summary>Thrown when no authentication session can be resolved from configuration —
/// no pre-configured session, no working authenticator, and no explicit fallback.</summary>
public sealed class SessionResolutionException : AuthenticationException
{
    /// <param name="message">Error message.</param>
    public SessionResolutionException(string message) : base(message) { }

    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public SessionResolutionException(string message, Exception inner) : base(message, inner) { }
}
