using System.Diagnostics;
using ReLib.Engine.Abstractions.Java;

namespace ReLib.Engine.Java;

/// <summary>A platform-specific Java discovery pass. The locator runs every applicable
/// strategy and merges its candidates; applicability is decided by the host OS.</summary>
internal interface IJavaDiscoveryStrategy
{
    bool IsApplicable { get; }
    Task<List<JavaRuntimeResult>> FindAsync(CancellationToken ct);
}

/// <summary>Windows: HKLM\SOFTWARE\JavaSoft registry scan (JDK/JRE, 64- and 32-bit views).</summary>
internal sealed class WindowsRegistryDiscovery : IJavaDiscoveryStrategy
{
    public bool IsApplicable => OperatingSystem.IsWindows();

    public async Task<List<JavaRuntimeResult>> FindAsync(CancellationToken ct)
    {
        var results = new List<JavaRuntimeResult>();
        // Guard kept: CA1416 uses the OperatingSystem.IsWindows() check to permit
        // registry access; the locator only invokes this strategy when IsApplicable.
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

                        var runtime = await JavaRuntimeLocator.InspectPathAsync(exe, ct)
                            .ConfigureAwait(false);
                        if (runtime is not null)
                            results.Add(runtime);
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
}

/// <summary>macOS: /usr/libexec/java_home -f json scan.</summary>
internal sealed class MacOSJavaHomeDiscovery : IJavaDiscoveryStrategy
{
    public bool IsApplicable => OperatingSystem.IsMacOS();

    public async Task<List<JavaRuntimeResult>> FindAsync(CancellationToken ct)
    {
        var results = new List<JavaRuntimeResult>();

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
                major = JavaRuntimeLocator.ParseMajorVersion(versionStr);
            }

            // If platform metadata has no version, inspect the runtime's release manifest.
            if (major == 0)
            {
                var runtime = JavaRuntimeLocator.ReadRelease(exe);
                if (runtime is not null)
                {
                    versionStr = runtime.Version;
                    major = runtime.MajorVersion;
                }
            }

            if (major > 0)
            {
                results.Add(new JavaRuntimeResult
                {
                    JavaPath = exe,
                    Version = versionStr,
                    MajorVersion = major,
                });
            }
        }
        catch
        {
            // Skip malformed entries
        }
    }
}

/// <summary>Linux: /usr/lib/jvm (or /usr/lib32/jvm) directory scan.</summary>
internal sealed class LinuxJvmDirDiscovery : IJavaDiscoveryStrategy
{
    public bool IsApplicable => !OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS();

    public Task<List<JavaRuntimeResult>> FindAsync(CancellationToken ct)
        => Task.FromResult(FindFromLinuxJvmDir());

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

                    var runtime = JavaRuntimeLocator.ReadRelease(exe);
                    if (runtime is not null)
                        results.Add(runtime);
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
}
