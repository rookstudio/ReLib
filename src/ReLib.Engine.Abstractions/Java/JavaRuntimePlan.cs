namespace ReLib.Engine.Abstractions.Java;

/// <summary>A pure description of one managed Java runtime and how to materialize it.</summary>
public sealed record JavaRuntimePlan
{
    /// <summary>Stable provider identifier, such as <c>mojang</c> or <c>adoptium</c>.</summary>
    public required string Provider { get; init; }

    /// <summary>Provider-defined immutable runtime identity.</summary>
    public required string RuntimeId { get; init; }

    /// <summary>Java major selected for this runtime.</summary>
    public required int MajorVersion { get; init; }

    /// <summary>All bounded artifacts required to materialize the runtime.</summary>
    public required IReadOnlyList<JavaRuntimeArtifact> Artifacts { get; init; }

    /// <summary>Confined path of the Java executable in the projected runtime tree.</summary>
    public required string ExecutablePath { get; init; }

    /// <summary>Unix mode to apply to the executable. Ignored on platforms without Unix modes.</summary>
    public int ExecutableMode { get; init; } = 0x1ED; // 0755

    /// <summary>How the artifacts become the runtime tree.</summary>
    public required JavaRuntimeTreeRecipe Recipe { get; init; }
}

/// <summary>One exactly bounded artifact in a managed Java runtime plan.</summary>
public sealed record JavaRuntimeArtifact
{
    /// <summary>Absolute provider URL.</summary>
    public required string Url { get; init; }

    /// <summary>Publisher-provided digest algorithm.</summary>
    public required JavaRuntimeDigestAlgorithm DigestAlgorithm { get; init; }

    /// <summary>Lowercase hexadecimal publisher digest.</summary>
    public required string Digest { get; init; }

    /// <summary>Exact publisher size in bytes.</summary>
    public required long Size { get; init; }

    /// <summary>Confined relative path in the source tree or archive staging area.</summary>
    public required string RelativePath { get; init; }

    /// <summary>Whether this file is executable after projection.</summary>
    public bool Executable { get; init; }

    /// <summary>Unix mode for this file when <see cref="Executable"/> is true.</summary>
    public int? UnixMode { get; init; }
}

/// <summary>Supported publisher digest algorithms for managed Java artifacts.</summary>
public enum JavaRuntimeDigestAlgorithm
{
    /// <summary>SHA-1, used by Mojang runtime manifests.</summary>
    Sha1,

    /// <summary>SHA-256, used by Adoptium package metadata.</summary>
    Sha256,
}
