namespace ReLib.Engine.Abstractions.Java;

/// <summary>Thrown when no Java runtime can be found or installed for a requirement.
/// The single failure semantic of the Java step — callers catch this type, never parse
/// messages or check nulls.</summary>
public sealed class JavaRuntimeNotFoundException : Exception
{
    /// <param name="message">Error message.</param>
    public JavaRuntimeNotFoundException(string message) : base(message) { }

    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public JavaRuntimeNotFoundException(string message, Exception inner) : base(message, inner) { }
}
