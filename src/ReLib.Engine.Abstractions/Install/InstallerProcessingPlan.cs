namespace ReLib.Engine.Abstractions.Install;

/// <summary>The official installer processing plan for an upstream Forge/NeoForge profile.
/// ReLib's install path runs this plan automatically after downloading the profile's files; a
/// caller that materialises files through its own effect system can execute the same steps
/// itself. Paths are absolute because the official processors receive absolute paths in their
/// arguments; the installer JAR itself is the one listed in <see cref="InstallPlan.Files"/> and is
/// also referenced by <see cref="InstallerJarPath"/>.</summary>
public sealed record InstallerProcessingPlan
{
    /// <summary>Absolute path to the installer JAR whose <c>install_profile.json</c> produced this
    /// plan. The JAR is a normal download entry in <see cref="InstallPlan.Files"/>.</summary>
    public required string InstallerJarPath { get; init; }

    /// <summary>Absolute game directory the processors run in and resolve their relative paths
    /// against.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>Absolute path of the completion marker ReLib writes after the whole plan succeeds.
    /// The marker content is engine-owned; a custom executor should keep its own completion state.
    /// ReLib itself treats the marker alone as insufficient and revalidates every declared output
    /// and staged data file before skipping the plan.</summary>
    public required string MarkerPath { get; init; }

    /// <summary>Absolute path of the patched client the launch profile expects, or null when the
    /// installer data does not declare a <c>PATCHED</c> value.</summary>
    public string? PatchedClientPath { get; init; }

    /// <summary>Client-side processors in installer order.</summary>
    public required IReadOnlyList<InstallerProcessorStep> Processors { get; init; }

    /// <summary>Files to extract from the installer JAR before running the processors, in the
    /// order the installer declares them.</summary>
    public required IReadOnlyList<InstallerDataFile> DataFiles { get; init; }
}

/// <summary>One official installer processor step.</summary>
public sealed record InstallerProcessorStep
{
    /// <summary>Processor JAR's Maven coordinate, used as a stable diagnostic name.</summary>
    public required string Name { get; init; }

    /// <summary>Absolute path to the processor JAR.</summary>
    public required string JarPath { get; init; }

    /// <summary>Main class declared by the processor JAR manifest, or null while that JAR is not
    /// on disk. <c>DescribeInstallAsync</c> deliberately does not download processor JARs just to
    /// read their manifests; after the plan's files are downloaded, call it again or read the
    /// manifest to fill this value.</summary>
    public string? MainClass { get; init; }

    /// <summary>Absolute classpath in launch order. The first entry is <see cref="JarPath"/>.</summary>
    public required IReadOnlyList<string> Classpath { get; init; }

    /// <summary>Fully expanded processor arguments, with installer data values and built-ins
    /// (<c>ROOT</c>, <c>LIBRARY_DIR</c>, <c>INSTALLER</c>, <c>MINECRAFT_JAR</c>,
    /// <c>MINECRAFT_VERSION</c>, <c>SIDE</c>) already substituted.</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>Artifacts the processor declares it produces. An empty list means the installer
    /// publishes no verifiable output and the processor must be run whenever the marker is absent.</summary>
    public required IReadOnlyList<InstallerOutput> Outputs { get; init; }
}

/// <summary>One declared processor output.</summary>
public sealed record InstallerOutput
{
    /// <summary>Absolute output path.</summary>
    public required string Path { get; init; }

    /// <summary>Lowercase SHA-1 declared by the installer, or null when the installer publishes
    /// no digest for this output.</summary>
    public string? Sha1 { get; init; }
}

/// <summary>One installer data file that must be extracted from the installer JAR before the
/// processors run (for example <c>/data/client.lzma</c>).</summary>
public sealed record InstallerDataFile
{
    /// <summary>Entry name inside the installer JAR without its leading slash.</summary>
    public required string EntryName { get; init; }

    /// <summary>Absolute destination path the processors read.</summary>
    public required string DestinationPath { get; init; }
}
