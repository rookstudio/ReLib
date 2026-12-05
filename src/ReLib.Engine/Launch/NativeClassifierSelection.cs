using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Libraries;

namespace ReLib.Engine.Launch;

/// <summary>One home for the two standalone-native metadata shapes and the classifier vocabulary
/// they use.
///
/// <para>Upstream Mojang metadata names a native artifact with a fourth Maven component
/// (<c>group:artifact:version:natives-macos-arm64</c>). Meta-launcher folds the same classifier
/// into the artifact id instead (<c>group:artifact-natives-macos-arm64:version</c>). The
/// classifier vocabulary is also not <see cref="Platform.OsName"/>: macOS natives are
/// <c>natives-macos</c>, while platform rules call the OS <c>osx</c>.</para></summary>
internal static class NativeClassifierSelection
{
    private const string Prefix = "natives-";

    /// <summary>The classifier for this process, e.g. <c>natives-linux</c> or
    /// <c>natives-macos-arm64</c>. Bare family classifiers are the x64 build; every other
    /// architecture carries its suffix.</summary>
    public static string ExpectedClassifier() => ExpectedClassifier(Platform.OsName, Platform.ArchName);

    /// <summary>Map a Mojang platform pair onto the standalone-native classifier vocabulary.</summary>
    public static string ExpectedClassifier(string osName, string archName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(osName);
        ArgumentException.ThrowIfNullOrWhiteSpace(archName);

        var family = Platform.OsFamily(osName);
        if (string.Equals(family, "osx", StringComparison.OrdinalIgnoreCase))
            family = "macos";

        return string.Equals(archName, "x64", StringComparison.OrdinalIgnoreCase)
            ? Prefix + family
            : $"{Prefix}{family}-{archName}";
    }

    /// <summary>True when <paramref name="classifier"/> is the one this process should unpack.
    /// Exactly one variant matches: accepting the bare family as well would extract both the x64
    /// and ARM64 jars into the same flat natives directory and make the surviving DLL depend on
    /// metadata order.</summary>
    public static bool IsPlatformClassifier(string classifier) =>
        IsPlatformClassifier(classifier, Platform.OsName, Platform.ArchName);

    /// <summary>Testable form of <see cref="IsPlatformClassifier(string)"/>.</summary>
    public static bool IsPlatformClassifier(string classifier, string osName, string archName) =>
        string.Equals(classifier, ExpectedClassifier(osName, archName), StringComparison.OrdinalIgnoreCase);

    /// <summary>Extract a standalone-native classifier from either metadata shape. Legacy entries
    /// with a <c>natives</c> map are not standalone and intentionally return false; their
    /// classifier comes from the map instead.</summary>
    public static bool TryGetStandaloneClassifier(string? mavenName, out string classifier)
    {
        classifier = string.Empty;
        if (string.IsNullOrWhiteSpace(mavenName))
            return false;

        var parts = mavenName.Split(':');

        // Upstream/Mojang shape: group:artifact:version:natives-<platform>[@extension].
        if (parts.Length >= 4)
        {
            var candidate = parts[3].Split('@')[0];
            if (!candidate.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                return false;
            classifier = candidate;
            return true;
        }

        // Meta-launcher shape: group:artifact-natives-<platform>:version.
        if (parts.Length == 3)
        {
            var artifact = parts[1].Split('@')[0];
            var marker = artifact.LastIndexOf("-natives-", StringComparison.OrdinalIgnoreCase);
            if (marker <= 0 || marker + "-natives-".Length >= artifact.Length)
                return false;

            classifier = Prefix + artifact[(marker + "-natives-".Length)..];
            return true;
        }

        return false;
    }

    /// <summary>True for every entry that contributes only extracted native payload, never a
    /// classpath jar: a legacy <c>natives</c> map or a standalone platform classifier.</summary>
    public static bool IsNativeOnly(LibraryEntry library) =>
        library.Natives != null || TryGetStandaloneClassifier(library.Name, out _);
}
