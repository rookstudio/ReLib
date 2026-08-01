using System.Runtime.InteropServices;

namespace ReLib.Meta.Abstractions;

/// <summary>
/// The single home for platform facts: current-OS naming and architecture following
/// Mojang conventions (<c>"linux"</c>, <c>"windows"</c>, <c>"osx"</c>, <c>"osx-arm64"</c>),
/// plus the OS matching rules launchers share. Every consumer reads from here instead
/// of re-deriving the platform — one source of truth, one place to test OS rules.
/// </summary>
public static class Platform
{
    /// <summary>Mojang-style OS name of the current process:
    /// <c>"linux"</c>, <c>"windows"</c>, <c>"osx"</c> (Intel Mac) or <c>"osx-arm64"</c> (Apple Silicon).</summary>
    public static string OsName { get; } = DetermineOsName();

    /// <summary>Mojang-style architecture name of the current process:
    /// <c>"x64"</c>, <c>"x86"</c>, <c>"arm64"</c> or <c>"arm32"</c>.</summary>
    public static string ArchName { get; } = DetermineArchName();

    /// <summary>True on Apple Silicon macOS — <see cref="OsName"/> is <c>"osx-arm64"</c>.</summary>
    public static bool IsArmMac { get; } = string.Equals(OsName, "osx-arm64", StringComparison.Ordinal);

    /// <summary>Does an actual OS name satisfy a rule's OS name, per Mojang conventions?
    /// <c>"osx"</c> covers both <c>"osx"</c> and <c>"osx-arm64"</c> (all macOS);
    /// <c>"osx-arm64"</c> matches only Apple Silicon; other names match exactly.</summary>
    public static bool OsNameMatches(string ruleOs, string actualOs)
    {
        if (string.Equals(ruleOs, "osx-arm64", StringComparison.OrdinalIgnoreCase))
            return string.Equals(actualOs, "osx-arm64", StringComparison.OrdinalIgnoreCase);

        if (string.Equals(ruleOs, "osx", StringComparison.OrdinalIgnoreCase))
            return string.Equals(actualOs, "osx", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(actualOs, "osx-arm64", StringComparison.OrdinalIgnoreCase);

        return string.Equals(ruleOs, actualOs, StringComparison.OrdinalIgnoreCase);
    }

    private static string DetermineOsName()
    {
        if (OperatingSystem.IsWindows()) return "windows";
        if (OperatingSystem.IsMacOS())
        {
            // Distinguish Apple Silicon from Intel macOS
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? "osx-arm64"
                : "osx";
        }
        return "linux"; // fallback
    }

    private static string DetermineArchName()
        => RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "arm64",
            Architecture.Arm => "arm32",
            _ => "x64",
        };
}
