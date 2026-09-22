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

/// <summary>No valid cached session is available for silent authentication.</summary>
public sealed class AuthSessionUnavailableException : AuthenticationException
{
    /// <param name="message">Optional override message; a default is used when null.</param>
    public AuthSessionUnavailableException(string? message = null)
        : base(message ?? "No valid cached authentication session is available.") { }
}

/// <summary>The requested authentication session cannot be refreshed without user interaction.</summary>
public sealed class AuthRefreshUnavailableException : AuthenticationException
{
    /// <param name="message">Optional override message; a default is used when null.</param>
    public AuthRefreshUnavailableException(string? message = null)
        : base(message ?? "No refresh token is available for this authentication session.") { }
}
