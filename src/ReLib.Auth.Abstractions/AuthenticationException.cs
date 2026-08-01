namespace ReLib.Auth.Abstractions;

/// <summary>Base exception for authentication errors.</summary>
public abstract class AuthenticationException : Exception
{
    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    protected AuthenticationException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Authentication flow was interrupted by the user.</summary>
public sealed class AuthFlowInterruptedException : AuthenticationException
{
    /// <param name="message">Optional override message; a default is used when null.</param>
    public AuthFlowInterruptedException(string? message = null) : base(message ?? "Auth flow interrupted by user.") { }
}

/// <summary>Authentication token has expired and cannot be refreshed.</summary>
public sealed class AuthTokenExpiredException : AuthenticationException
{
    /// <param name="message">Optional override message; a default is used when null.</param>
    public AuthTokenExpiredException(string? message = null) : base(message ?? "Token expired.") { }
}
