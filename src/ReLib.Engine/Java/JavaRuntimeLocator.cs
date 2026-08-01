using System.Diagnostics;
using System.Text.RegularExpressions;
using ReLib.Engine.Abstractions.Java;
namespace ReLib.Engine.Java;

/// <summary>Finds Java runtimes on the local system with platform-specific discovery.</summary>
public sealed class JavaRuntimeLocator : IJavaRuntimeLocator
{
    private static readonly Regex VersionPattern = new(
        @"(?:openjdk|java)\s+version\s+""(?<version>[\d.]+(?:_[\d]+)?)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Find the first Java runtime discovered on this system.</summary>
    public async Task<JavaRuntimeResult?> FindAnyAsync(CancellationToken ct = default)
    {
        var candidates = await FindAllCandidatesAsync(ct).ConfigureAwait(false);
        return candidates.FirstOrDefault();
    }

    /// <summary>Find a runtime matching the requirement; falls back to any runtime.</summary>
    public async Task<JavaRuntimeResult?> FindAsync(JavaRequirement requirement, CancellationToken ct = default)
    {
        var candidates = await FindAllCandidatesAsync(ct).ConfigureAwait(false);

        if (requirement.MajorVersions.Count == 0)
            return candidates.FirstOrDefault();

        return candidates.FirstOrDefault(r =>
            requirement.MajorVersions.Contains(r.MajorVersion))
            ?? candidates.FirstOrDefault();
    }

    private static async Task<List<JavaRuntimeResult>> FindAllCandidatesAsync(CancellationToken ct)
    {
        var candidates = new List<JavaRuntimeResult>();

        // Try platform-specific discovery first
        if (OperatingSystem.IsWindows())
            candidates.AddRange(await FindFromWindowsRegistryAsync(ct).ConfigureAwait(false));
        else if (OperatingSystem.IsMacOS())
            candidates.AddRange(await FindFromMacOSJavaHomeAsync(ct).ConfigureAwait(false));
        else
            candidates.AddRange(FindFromLinuxJvmDir());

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

    // ── Version parsing ──────────────────────────────────────

    internal static (string Version, int MajorVersion) ParseJavaVersion(string javaPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = javaPath,
                Arguments = "-version",
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = new System.Diagnostics.Process { StartInfo = psi };
            process.Start();

            // java -version writes to stderr
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(5000);

            var output = stderr;
            if (string.IsNullOrEmpty(output))
                output = process.StandardOutput.ReadToEnd();

            var match = VersionPattern.Match(output);
            if (match.Success)
            {
                var versionStr = match.Groups["version"].Value;
                var major = ParseMajorVersion(versionStr);
                return (versionStr, major);
            }
        }
        catch
        {
            // Ignore — can't parse version from this JVM
        }

        return ("unknown", 0);
    }

    internal static int ParseMajorVersion(string version)
    {
        // Java 8 and earlier: 1.8.x → 8
        // Java 9 and later: 9, 11, 17, 21, etc.
        if (version.StartsWith("1."))
        {
            var parts = version.Split('.');
            if (parts.Length >= 2 && int.TryParse(parts[1], out var minor))
                return minor;
        }

        var firstDot = version.IndexOf('.');
        if (firstDot > 0 && int.TryParse(version[..firstDot], out var major))
            return major;

        if (int.TryParse(version, out major))
            return major;

        return 0;
    }

    // ── Windows Registry (HKLM\SOFTWARE\JavaSoft) ────────────

    private static async Task<List<JavaRuntimeResult>> FindFromWindowsRegistryAsync(CancellationToken ct)
    {
        var results = new List<JavaRuntimeResult>();
        if (!OperatingSystem.IsWindows())
            return results;

        await Task.Yield(); // Registry access is synchronous but we yield to keep the pattern

        try
        {
            // Check JDK and JRE in both 64-bit and 32-bit registry views
            var registryPaths = new[]
            {
                @"SOFTWARE\JavaSoft\JDK",
                @"SOFTWARE\JavaSoft\JRE",
                @"SOFTWARE\JavaSoft\Java Development Kit",
                @"SOFTWARE\JavaSoft\Java Runtime Environment",
                @"SOFTWARE\WOW6432Node\JavaSoft\JDK",
                @"SOFTWARE\WOW6432Node\JavaSoft\JRE",
            };

            foreach (var regPath in registryPaths)
            {
                try
                {
                    using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(regPath);
                    if (key == null) continue;

                    foreach (var subKeyName in key.GetSubKeyNames())
                    {
                        using var versionKey = key.OpenSubKey(subKeyName);
                        if (versionKey == null) continue;

                        var javaHome = versionKey.GetValue("JavaHome") as string;
                        if (string.IsNullOrEmpty(javaHome)) continue;

                        var exe = Path.Combine(javaHome, "bin", "java.exe");
                        if (!File.Exists(exe)) continue;

                        var (version, major) = ParseJavaVersion(exe);
                        results.Add(new JavaRuntimeResult
                        {
                            JavaPath = exe,
                            Version = version,
                            MajorVersion = major,
                        });
                    }
                }
                catch
                {
                    // Skip inaccessible registry keys
                }
            }
        }
        catch
        {
            // Registry access may fail on some systems
        }

        return results;
    }

    // ── macOS /usr/libexec/java_home ─────────────────────────

    private static async Task<List<JavaRuntimeResult>> FindFromMacOSJavaHomeAsync(CancellationToken ct)
    {
        var results = new List<JavaRuntimeResult>();
        if (!OperatingSystem.IsMacOS())
            return results;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/libexec/java_home",
                Arguments = "-f json",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = new System.Diagnostics.Process { StartInfo = psi };
            process.Start();

            var stdout = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);

            if (string.IsNullOrEmpty(stdout))
                return results;

            // Parse JSON array of JVM entries
            // Output format (macOS Ventura+): [{"JVMHomePath":"...","JVMPlatformVersion":"17.0.10","JVMMatches":true}]
            // Older macOS: single object
            using var doc = System.Text.Json.JsonDocument.Parse(stdout);

            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var element in doc.RootElement.EnumerateArray())
                    TryAddFromMacOSEntry(element, results);
            }
            else if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                TryAddFromMacOSEntry(doc.RootElement, results);
            }
        }
        catch
        {
            // java_home may not be available or parseable
        }

        return results;
    }

    private static void TryAddFromMacOSEntry(System.Text.Json.JsonElement entry, List<JavaRuntimeResult> results)
    {
        try
        {
            if (!entry.TryGetProperty("JVMHomePath", out var homeProp))
                return;

            var javaHome = homeProp.GetString();
            if (string.IsNullOrEmpty(javaHome)) return;

            var exe = Path.Combine(javaHome, "bin", "java");
            if (!File.Exists(exe)) return;

            var versionStr = "unknown";
            var major = 0;

            if (entry.TryGetProperty("JVMPlatformVersion", out var versionProp))
            {
                versionStr = versionProp.GetString() ?? "unknown";
                major = ParseMajorVersion(versionStr);
            }

            // If we don't have a version, try parsing from java -version
            if (major == 0)
            {
                var parsed = ParseJavaVersion(exe);
                versionStr = parsed.Version;
                major = parsed.MajorVersion;
            }

            results.Add(new JavaRuntimeResult
            {
                JavaPath = exe,
                Version = versionStr,
                MajorVersion = major,
            });
        }
        catch
        {
            // Skip malformed entries
        }
    }

    // ── Linux /usr/lib/jvm scan ──────────────────────────────

    private static List<JavaRuntimeResult> FindFromLinuxJvmDir()
    {
        var results = new List<JavaRuntimeResult>();

        var jvmDir = "/usr/lib/jvm";
        if (!Directory.Exists(jvmDir))
            jvmDir = "/usr/lib32/jvm";
        if (!Directory.Exists(jvmDir))
            return results;

        try
        {
            foreach (var dir in Directory.GetDirectories(jvmDir))
            {
                try
                {
                    var exe = Path.Combine(dir, "bin", "java");
                    if (!File.Exists(exe)) continue;

                    var (version, major) = ParseJavaVersion(exe);
                    results.Add(new JavaRuntimeResult
                    {
                        JavaPath = exe,
                        Version = version,
                        MajorVersion = major,
                    });
                }
                catch
                {
                    // Skip inaccessible directories
                }
            }
        }
        catch
        {
            // Directory enumeration may fail
        }

        return results;
    }

    // ── Fallback: JAVA_HOME and PATH ─────────────────────────

    private static JavaRuntimeResult? FindJavaFromJavaHome()
    {
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (string.IsNullOrEmpty(javaHome)) return null;

        var exe = OperatingSystem.IsWindows() ? "java.exe" : "java";
        var path = Path.Combine(javaHome, "bin", exe);
        if (!File.Exists(path)) return null;

        var (version, major) = ParseJavaVersion(path);
        return new JavaRuntimeResult
        {
            JavaPath = path,
            Version = version,
            MajorVersion = major,
        };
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
                    var (version, major) = ParseJavaVersion(fullPath);
                    return new JavaRuntimeResult
                    {
                        JavaPath = fullPath,
                        Version = version,
                        MajorVersion = major,
                    };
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
