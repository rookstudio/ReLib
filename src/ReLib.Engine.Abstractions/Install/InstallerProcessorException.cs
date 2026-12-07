namespace ReLib.Engine.Abstractions.Install;

/// <summary>An official loader installer processor failed: non-zero exit, missing output, or an
/// output whose digest did not match the installer's declaration. The message names the
/// processor so the launcher can show an actionable error.</summary>
public sealed class InstallerProcessorException : InvalidOperationException
{
    /// <summary>Create the exception with a message.</summary>
    public InstallerProcessorException(string message) : base(message) { }

    /// <summary>Create the exception with a message and an underlying cause.</summary>
    public InstallerProcessorException(string message, Exception innerException)
        : base(message, innerException) { }
}
