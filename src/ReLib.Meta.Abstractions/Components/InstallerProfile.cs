namespace ReLib.Meta.Abstractions.Components;

using ReLib.Meta.Abstractions.Libraries;

/// <summary>The official loader installer's post-download instructions. For Forge/NeoForge 1.13+
/// the downloadable version profile names artifacts that only the installer's processors can
/// produce (the patched client jar and generated libraries). This record carries exactly what the
/// installer's <c>install_profile.json</c> says is needed, so the engine can run those processors
/// once and make the profile launchable without a second installer or ForgeWrapper.</summary>
public sealed record InstallerProfile
{
    /// <summary>Stable identity of this installer profile (component uid + version), used for the
    /// completion marker. Never a filesystem path.</summary>
    public required string Id { get; init; }

    /// <summary>Version string the installer profile declares (e.g. <c>1.20.1-forge-47.4.10</c>).</summary>
    public string? Version { get; init; }

    /// <summary>The Minecraft version the processors target.</summary>
    public string? MinecraftVersion { get; init; }

    /// <summary>The installer JAR itself. It is downloaded through the normal install pipeline and
    /// is also the archive data files such as <c>/data/client.lzma</c> are extracted from.</summary>
    public required LibraryEntry InstallerJar { get; init; }

    /// <summary>Installer data values keyed by the placeholder name used in processor arguments.
    /// A value has a client and a server form; ReLib installs the client side only.</summary>
    public IReadOnlyDictionary<string, InstallerDataValue> Data { get; init; } =
        new Dictionary<string, InstallerDataValue>(StringComparer.Ordinal);

    /// <summary>Processors in installer order. Entries whose <see cref="InstallerProcessor.Sides"/>
    /// does not name <c>client</c> are skipped for a client install.</summary>
    public IReadOnlyList<InstallerProcessor> Processors { get; init; } = [];
}

/// <summary>One installer data value. The installer publishes a client and a server variant; a
/// bare string value is normalized into both.</summary>
public sealed record InstallerDataValue
{
    /// <summary>Value used for a client install.</summary>
    public string? Client { get; init; }

    /// <summary>Value used for a server install.</summary>
    public string? Server { get; init; }
}

/// <summary>One official installer processor: a Java main class packaged in
/// <see cref="Jar"/>, run with <see cref="Classpath"/> and <see cref="Arguments"/>. Outputs that
/// carry a digest are verified after the processor exits.</summary>
public sealed record InstallerProcessor
{
    /// <summary>Sides this processor applies to (<c>client</c>, <c>server</c>). Empty runs on
    /// both sides.</summary>
    public IReadOnlyList<string> Sides { get; init; } = [];

    /// <summary>Maven coordinate of the processor's own JAR. Its manifest declares the main class.</summary>
    public required string Jar { get; init; }

    /// <summary>Maven coordinates of the processor's classpath dependencies.</summary>
    public IReadOnlyList<string> Classpath { get; init; } = [];

    /// <summary>Processor arguments before placeholder/data expansion.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Expected outputs: an expanded path key mapped to an expected SHA-1 value. An empty
    /// map means the processor publishes no verifiable output.</summary>
    public IReadOnlyDictionary<string, string> Outputs { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
