namespace ReLib.Engine.Abstractions.Placeholders;

/// <summary>Launch-time options passed to ContextBuilder.
/// These come from ReLibConfig sub-objects but are defined here to avoid
/// a reverse dependency from Engine to ReLib.</summary>
public sealed record ContextBuilderOptions
{
    /// <summary>-Xmx value (e.g. "2G"), null = skip.</summary>
    public string? MaxMemory { get; init; }
    /// <summary>-Xms value (e.g. "1G"), null = skip.</summary>
    public string? InitialMemory { get; init; }
    /// <summary>Window width in pixels (--width); null = omit.</summary>
    public int? WindowWidth { get; init; }

    /// <summary>Window height in pixels (--height); null = omit.</summary>
    public int? WindowHeight { get; init; }

    /// <summary>Start fullscreen (--fullscreen); null = omit.</summary>
    public bool? Fullscreen { get; init; }

    /// <summary>Server address to auto-join (--server); null = omit.</summary>
    public string? ServerAddress { get; init; }

    /// <summary>Server port (--port); null = omit.</summary>
    public ushort? ServerPort { get; init; }
}
