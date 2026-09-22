namespace ReLib.Engine.Abstractions.Java;

/// <summary>Projection performed after every runtime artifact is fetched and verified.</summary>
public sealed record JavaRuntimeTreeRecipe
{
    /// <summary>Projection kind.</summary>
    public required JavaRuntimeTreeRecipeKind Kind { get; init; }

    /// <summary>Remove this many leading archive path components before projection.</summary>
    public int StripLeadingPathComponents { get; init; }
}

/// <summary>Supported managed Java tree projection recipes.</summary>
public enum JavaRuntimeTreeRecipeKind
{
    /// <summary>Project each artifact directly to its relative path.</summary>
    Files,

    /// <summary>Extract a gzip-compressed tar archive.</summary>
    TarGzip,

    /// <summary>Extract a ZIP archive.</summary>
    Zip,
}
