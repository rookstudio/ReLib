namespace ReLib.Engine.Launch;

/// <summary>Shared path resolution helpers for the launch pipeline.</summary>
internal static class PathUtils
{
    /// <summary>Convert a Maven coordinate (group:artifact:version[:classifier]) to a relative JAR path.</summary>
    public static string MavenToRelativePath(string mavenCoordinate)
    {
        // Maven coordinates may carry an explicit extension via "@ext" on the final component
        // (e.g. "de.oceanlabs.mcp:mcp_config:1.20.1-20230612.114412@zip"). Split it off first;
        // default to "jar" when absent.
        var extension = "jar";
        var atIndex = mavenCoordinate.IndexOf('@', StringComparison.Ordinal);
        if (atIndex >= 0)
        {
            extension = mavenCoordinate[(atIndex + 1)..];
            mavenCoordinate = mavenCoordinate[..atIndex];
        }

        var parts = mavenCoordinate.Split(':');
        if (parts.Length < 3)
            throw new ArgumentException($"Invalid Maven coordinate: {mavenCoordinate}");
        var group = parts[0].Replace('.', '/');
        var artifact = parts[1];
        var version = parts[2];
        var classifier = parts.Length >= 4 ? $"-{parts[3]}" : "";
        return $"{group}/{artifact}/{version}/{artifact}-{version}{classifier}.{extension}";
    }

    /// <summary>Resolve the game directory for a version.</summary>
    public static string ResolveGameDir(PathsConfig paths, string version)
    {
        return paths.GameDirectory
            ?? Path.Combine(Environment.CurrentDirectory, "minecraft", version);
    }

    /// <summary>Resolve the final instance-local natives extraction directory.</summary>
    public static string ResolveNativesDir(PathsConfig paths, string gameDir)
    {
        return paths.NativesDirectory
            ?? Path.Combine(gameDir, "natives");
    }

    /// <summary>Resolve the assets root directory.</summary>
    public static string ResolveAssetsDir(PathsConfig paths, string gameDir)
    {
        return paths.AssetsDirectory
            ?? Path.Combine(gameDir, "assets");
    }

    /// <summary>Resolve the libraries directory.</summary>
    public static string ResolveLibrariesDir(PathsConfig paths, string gameDir)
    {
        return paths.LibrariesDirectory
            ?? Path.Combine(gameDir, "libraries");
    }

    /// <summary>Ensure the game directory exists. The game itself creates its own subdirectories
    /// (saves, resourcepacks, mods, etc.) — the engine only guarantees the root is present.</summary>
    public static void EnsureDirectories(PathsConfig paths, string version)
    {
        var gameDir = ResolveGameDir(paths, version);
        Directory.CreateDirectory(gameDir);
    }
}
