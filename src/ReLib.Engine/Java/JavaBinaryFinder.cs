namespace ReLib.Engine.Java;

/// <summary>Searches a runtime directory for the <c>java</c> binary.</summary>
internal static class JavaBinaryFinder
{
    /// <summary>Locate the <c>java</c> (or <c>java.exe</c>) binary inside
    /// <paramref name="runtimeDir"/>. Checks common locations first, then
    /// falls back to a recursive search.</summary>
    public static string? FindInDirectory(string runtimeDir)
    {
        if (!Directory.Exists(runtimeDir))
            return null;

        // Common locations for the java binary
        var candidates = new[]
        {
            Path.Combine(runtimeDir, "bin", "java"),
            Path.Combine(runtimeDir, "jre", "bin", "java"),
            Path.Combine(runtimeDir, "jdk", "bin", "java"),
        };

        foreach (var candidate in candidates)
        {
            // Try with .exe on Windows
            var path = OperatingSystem.IsWindows() ? candidate + ".exe" : candidate;
            if (File.Exists(path))
                return Path.GetFullPath(path);
        }

        // Search recursively in runtimeDir for a java binary
        try
        {
            var javaExe = OperatingSystem.IsWindows() ? "java.exe" : "java";
            var allJavaFiles = Directory.GetFiles(runtimeDir, javaExe, SearchOption.AllDirectories);
            if (allJavaFiles.Length > 0)
                return Path.GetFullPath(allJavaFiles[0]);
        }
        catch
        {
            // Ignore directory access errors
        }

        return null;
    }
}
