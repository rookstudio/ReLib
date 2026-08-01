namespace ReLib.Meta.Abstractions.Sourcing;

/// <summary>Base exception for meta-source errors.</summary>
public abstract class MetaSourceException : Exception
{
    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    protected MetaSourceException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Component not found in source matching uid+version.</summary>
public sealed class ComponentNotFoundException : MetaSourceException
{
    /// <summary>The requested component uid.</summary>
    public string Uid { get; }

    /// <summary>The requested component version.</summary>
    public string Version { get; }

    /// <param name="uid">The requested component uid.</param>
    /// <param name="version">The requested component version.</param>
    /// <param name="message">Optional override message; a default is generated from uid+version.</param>
    public ComponentNotFoundException(string uid, string version, string? message = null)
        : base(message ?? $"Component '{uid}' version '{version}' not found.")
    {
        Uid = uid;
        Version = version;
    }
}

/// <summary>Source is unavailable (network error, timeout, 5xx).</summary>
public sealed class MetaSourceUnavailableException : MetaSourceException
{
    /// <summary>The component uid whose source was unavailable.</summary>
    public string Uid { get; }

    /// <param name="uid">The component uid whose source was unavailable.</param>
    /// <param name="message">Detail of the unavailability.</param>
    /// <param name="inner">The underlying network/HTTP exception.</param>
    public MetaSourceUnavailableException(string uid, string message, Exception inner)
        : base($"Source for '{uid}' unavailable: {message}", inner)
    {
        Uid = uid;
    }
}

/// <summary>Response from source is malformed (unexpected structure, parse failure).</summary>
public sealed class MalformedResponseException : MetaSourceException
{
    /// <summary>Name of the source that returned the malformed response.</summary>
    public string SourceName { get; }

    /// <param name="sourceName">Name of the source that returned the malformed response.</param>
    /// <param name="message">Detail of the malformation.</param>
    /// <param name="inner">The underlying parse/deserialization exception, if any.</param>
    public MalformedResponseException(string sourceName, string message, Exception? inner = null)
        : base($"Malformed response from {sourceName}: {message}", inner)
    {
        SourceName = sourceName;
    }
}
