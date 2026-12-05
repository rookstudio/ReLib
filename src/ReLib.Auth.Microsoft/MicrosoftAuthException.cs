namespace ReLib.Auth.Microsoft;

/// <summary>Exception specific to Microsoft authentication failures.</summary>
public sealed class MicrosoftAuthException : AuthenticationException
{
    /// <param name="message">Error message.</param>
    public MicrosoftAuthException(string message) : base(message) { }

    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public MicrosoftAuthException(string message, Exception inner) : base(message, inner) { }
}
