using System.Text.RegularExpressions;
using ReLib.Engine.Abstractions.Java;
namespace ReLib.Engine.Java;

/// <summary>Finds Java runtimes on the local system from their published runtime manifests.</summary>
internal sealed class JavaRuntimeLocator : IJavaRuntimeLocator
{
    private static readonly Regex ReleaseVersionPattern = new(
        "^JAVA_VERSION=\\\"(?<version>[^\\\"]+)\\\"$",
        RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly IReadOnlyList<IJavaDiscoveryStrategy> Strategies =
        [new WindowsRegistryDiscovery(), new MacOSJavaHomeDiscovery(), new LinuxJvmDirDiscovery()];

    /// <summary>Find the first Java runtime discovered on this system.</summary>
    public async Task<JavaRuntimeResult?> FindAnyAsync(CancellationToken ct = default)
    {
        var candidates = await FindAllCandidatesAsync(ct).ConfigureAwait(false);
        return candidates.FirstOrDefault();
    }

    /// <summary>Inspect exactly one Java executable from its sibling runtime manifest.</summary>
    public Task<JavaRuntimeResult?> InspectAsync(
        string javaPath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(ReadRelease(javaPath));
    }

    /// <summary>Find a runtime matching the requirement, never an incompatible fallback.</summary>
    public async Task<JavaRuntimeResult?> FindAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
    {
        var candidates = await FindAllCandidatesAsync(ct).ConfigureAwait(false);

        if (requirement.MajorVersions.Count == 0)
            return candidates.FirstOrDefault(r => r.MajorVersion > 0);

        return candidates.FirstOrDefault(r =>
            requirement.MajorVersions.Contains(r.MajorVersion));
    }

    private static async Task<List<JavaRuntimeResult>> FindAllCandidatesAsync(CancellationToken ct)
    {
        var candidates = new List<JavaRuntimeResult>();

        // Try platform-specific discovery first
        foreach (var s in Strategies)
            if (s.IsApplicable)
                candidates.AddRange(await s.FindAsync(ct).ConfigureAwait(false));

        // Try JAVA_HOME
        var fromJavaHome = FindJavaFromJavaHome();
        if (fromJavaHome != null)
            candidates.Add(fromJavaHome);

        // Try PATH
        var fromPath = FindJavaInPath();
        if (fromPath != null)
            candidates.Add(fromPath);

        // Deduplicate by JavaPath
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<JavaRuntimeResult>(candidates.Count);
        foreach (var c in candidates)
        {
            if (seen.Add(c.JavaPath))
                results.Add(c);
        }

        return results;
    }


    internal static Task<JavaRuntimeResult?> InspectPathAsync(
        string javaPath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(ReadRelease(javaPath));
    }

    internal static JavaRuntimeResult? ReadRelease(string javaPath)
    {
        try
        {
            if (!File.Exists(javaPath))
                return null;

            var directory = Path.GetDirectoryName(Path.GetFullPath(javaPath));
            if (directory is null)
                return null;

            var release = Path.Combine(Directory.GetParent(directory)?.FullName ?? string.Empty, "release");
            if (!File.Exists(release))
                return null;

            var match = ReleaseVersionPattern.Match(File.ReadAllText(release));
            if (!match.Success)
                return null;

            var version = match.Groups["version"].Value;
            var major = ParseMajorVersion(version);
            return major == 0
                ? null
                : new JavaRuntimeResult
                {
                    JavaPath = Path.GetFullPath(javaPath),
                    Version = version,
                    MajorVersion = major,
                };
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static int ParseMajorVersion(string version)
    {
        // Java 8 and earlier: 1.8.x → 8
        // Java 9 and later: 9, 11, 17, 21, etc.
        if (version.StartsWith("1.", StringComparison.Ordinal))
        {
            var parts = version.Split('.');
            if (parts.Length >= 2 && int.TryParse(parts[1], out var minor))
                return minor;
        }

        var firstDot = version.IndexOf('.', StringComparison.Ordinal);
        if (firstDot > 0 && int.TryParse(version[..firstDot], out var major))
            return major;

        if (int.TryParse(version, out major))
            return major;

        return 0;
    }









    private static JavaRuntimeResult? FindJavaFromJavaHome()
    {
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (string.IsNullOrEmpty(javaHome)) return null;

        var exe = OperatingSystem.IsWindows() ? "java.exe" : "java";
        var path = Path.Combine(javaHome, "bin", exe);
        if (!File.Exists(path)) return null;

        return ReadRelease(path);
    }

    private static JavaRuntimeResult? FindJavaInPath()
    {
        var exe = OperatingSystem.IsWindows() ? "java.exe" : "java";

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (pathEnv == null) return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator))
        {
            try
            {
                var fullPath = Path.Combine(dir, exe);
                if (File.Exists(fullPath))
                {
                    return ReadRelease(fullPath);
                }
            }
            catch
            {
                // Skip invalid path entries
            }
        }

        return null;
    }
}
