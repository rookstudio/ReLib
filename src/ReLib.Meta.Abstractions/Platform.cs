using System.Runtime.InteropServices;

namespace ReLib.Meta.Abstractions;

/// <summary>
/// The single home for platform facts: current-OS naming and architecture following
/// Mojang conventions (<c>"linux"</c>, <c>"windows"</c>, <c>"osx"</c>, <c>"osx-arm64"</c>,
/// <c>"linux-arm64"</c>, …), plus the OS matching rules launchers share. Every consumer reads
/// from here instead of re-deriving the platform — one source of truth, one place to test OS rules.
/// </summary>
public static class Platform
{
    /// <summary>Mojang/meta-launcher OS name of the current process. One of
    /// <c>"windows"</c>, <c>"windows-arm64"</c>, <c>"linux"</c>, <c>"linux-arm64"</c>,
    /// <c>"linux-arm32"</c>, <c>"linux-riscv64"</c>, <c>"osx"</c> (Intel Mac) or
    /// <c>"osx-arm64"</c> (Apple Silicon).
    /// <para>The architecture-qualified names are not cosmetic: modern LWJGL metadata gates its
    /// platform-patched variants on them (<c>allow os.name=linux-arm64</c> alongside
    /// <c>disallow os.name=linux-arm64</c> on the stock variant), so reporting a bare
    /// <c>"linux"</c> on an ARM machine both hides the ARM build and lets the x86_64 build
    /// through. A family-level rule such as <c>allow os.name=linux</c> still matches — see
    /// <see cref="OsNameMatches"/>.</para></summary>
    public static string OsName { get; } = DetermineOsName();

    /// <summary>Mojang-style architecture name of the current process:
    /// <c>"x64"</c>, <c>"x86"</c>, <c>"arm64"</c>, <c>"arm32"</c> or <c>"riscv64"</c>.</summary>
    public static string ArchName { get; } = DetermineArchName();

    /// <summary>OS version string of the current machine, in the form Mojang's
    /// <c>rules[].os.version</c> regexes are written against (e.g. <c>"10.0.19045.0"</c> on
    /// Windows 10). Taken from <see cref="Environment.OSVersion"/>.</summary>
    public static string OsVersion { get; } = Environment.OSVersion.Version.ToString();

    /// <summary>True on Apple Silicon macOS — <see cref="OsName"/> is <c>"osx-arm64"</c>.</summary>
    public static bool IsArmMac { get; } = string.Equals(OsName, "osx-arm64", StringComparison.Ordinal);

    /// <summary>The OS family an OS name belongs to: <c>"linux"</c>, <c>"windows"</c> or
    /// <c>"osx"</c>. Architecture-qualified names carry the family before the first <c>'-'</c>
    /// (<c>"linux-arm64"</c> → <c>"linux"</c>), and a family name is its own family.</summary>
    public static string OsFamily(string osName)
    {
        ArgumentNullException.ThrowIfNull(osName);
        var dash = osName.IndexOf('-', StringComparison.Ordinal);
        return dash < 0 ? osName : osName[..dash];
    }

    /// <summary>Does an actual OS name satisfy a rule's OS name, per Mojang/meta-launcher
    /// conventions?
    /// <para>The match is asymmetric by design. A <em>family</em> rule covers every variant of that
    /// family: <c>"osx"</c> matches both <c>"osx"</c> and <c>"osx-arm64"</c>, <c>"linux"</c> matches
    /// <c>"linux-arm64"</c>, and <c>"windows"</c> matches <c>"windows-arm64"</c> — that is how
    /// metadata written before the ARM ports keeps applying to ARM machines. A <em>variant</em> rule
    /// matches only that exact variant, so <c>"linux-arm64"</c> never matches plain
    /// <c>"linux"</c>; otherwise an ARM-only native would land on an x86_64 classpath.</para></summary>
    public static bool OsNameMatches(string ruleOs, string actualOs)
    {
        ArgumentNullException.ThrowIfNull(ruleOs);

        if (string.Equals(ruleOs, actualOs, StringComparison.OrdinalIgnoreCase))
            return true;

        // Only a bare family name broadens; a variant name is exact-match only.
        return ruleOs.IndexOf('-', StringComparison.Ordinal) < 0 &&
               string.Equals(ruleOs, OsFamily(actualOs), StringComparison.OrdinalIgnoreCase);
    }

    private static string DetermineOsName()
    {
        var arch = RuntimeInformation.ProcessArchitecture;

        if (OperatingSystem.IsWindows())
            return arch == Architecture.Arm64 ? "windows-arm64" : "windows";

        if (OperatingSystem.IsMacOS())
        {
            // Distinguish Apple Silicon from Intel macOS
            return arch == Architecture.Arm64 ? "osx-arm64" : "osx";
        }

        return arch switch
        {
            Architecture.Arm64 => "linux-arm64",
            Architecture.Arm => "linux-arm32",
            Architecture.RiscV64 => "linux-riscv64",
            _ => "linux", // fallback
        };
    }

    private static string DetermineArchName()
        => RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            Architecture.Arm => "arm32",
            Architecture.RiscV64 => "riscv64",
            // Last resort for an architecture Minecraft metadata has no vocabulary for. Rules
            // constrain os.arch only to x86/x64/arm64, so the common desktop answer is the least
            // surprising default.
            _ => "x64",
        };
}
