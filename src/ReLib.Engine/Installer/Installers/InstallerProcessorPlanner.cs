using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;

namespace ReLib.Engine.Installer.Installers;

internal sealed record PlannedProcessor(
    string Name,
    string MainClass,
    string Classpath,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<PlannedOutput> Outputs);

internal sealed record PlannedOutput(string Path, string? Sha1);

internal sealed record PlannedDataFile(string EntryName, string DestinationPath);

internal sealed record InstallerPlan(
    string MarkerPath,
    string? PatchedPath,
    IReadOnlyList<PlannedProcessor> Processors,
    IReadOnlyList<PlannedDataFile> DataFiles);

/// <summary>Expands an <see cref="InstallerProfile"/> into concrete paths and arguments, following
/// the official installer's rules: <c>[maven]</c> values are library artifacts, quoted values are
/// literals, everything else is extracted from the installer JAR, and <c>{KEY}</c> tokens come from
/// the data map plus the seven built-ins the installer defines.</summary>
internal static class InstallerProcessorPlanner
{
    private static readonly Regex Token = new(
        @"\{(?<name>[A-Za-z_][A-Za-z0-9_]*)\}", RegexOptions.Compiled);

    private const string StagingDirectoryName = ".relib-installer";

    public static InstallerPlan Create(
        InstallerProfile profile,
        string gameDirectory,
        string libraryDirectory,
        string minecraftVersion,
        string installerJarPath)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var gameDir = Path.GetFullPath(gameDirectory);
        var libraryDir = Path.GetFullPath(libraryDirectory);
        var installerPath = Path.GetFullPath(installerJarPath);
        var staging = StagingDirectory(profile, gameDir);

        var (data, dataFiles) = ResolveData(
            profile, gameDir, libraryDir, minecraftVersion, installerPath, staging);

        var processors = new List<PlannedProcessor>();
        foreach (var processor in profile.Processors)
        {
            if (processor.Sides.Count > 0
                && !processor.Sides.Contains("client", StringComparer.OrdinalIgnoreCase))
                continue;

            var jarPath = LibraryPath(processor.Jar, libraryDir);
            if (!File.Exists(jarPath))
                throw new InstallerProcessorException(
                    $"Installer processor JAR was not downloaded: {processor.Jar} ({jarPath})");

            var classpath = new List<string>(processor.Classpath.Count + 1) { jarPath };
            foreach (var coordinate in processor.Classpath)
            {
                var dependency = LibraryPath(coordinate, libraryDir);
                if (!File.Exists(dependency))
                {
                    throw new InstallerProcessorException(
                        $"Installer processor dependency was not downloaded: {coordinate} ({dependency})");
                }
                classpath.Add(dependency);
            }

            var arguments = processor.Arguments
                .Select(argument => Expand(argument, data, libraryDir))
                .ToList();

            var outputs = new List<PlannedOutput>(processor.Outputs.Count);
            foreach (var (key, digest) in processor.Outputs)
            {
                outputs.Add(new PlannedOutput(
                    Expand(key, data, libraryDir),
                    ExpandDigest(digest, data, libraryDir)));
            }

            processors.Add(new PlannedProcessor(
                Name: processor.Jar,
                MainClass: ReadMainClass(jarPath),
                Classpath: string.Join(Path.PathSeparator, classpath),
                Arguments: arguments,
                Outputs: outputs));
        }

        return new InstallerPlan(
            MarkerPath: MarkerPath(profile, gameDir),
            PatchedPath: ResolvePatchedPath(profile, libraryDir, staging),
            Processors: processors,
            DataFiles: dataFiles);
    }

    /// <summary>Whether the key client artifact the launch profile expects already exists. This is
    /// the same check the launch guard uses; the marker is not required because a user may have
    /// installed the loader with an official installer into the same layout.</summary>
    public static bool IsPrepared(
        InstallerProfile profile,
        string gameDirectory,
        string libraryDirectory)
    {
        var gameDir = Path.GetFullPath(gameDirectory);
        var libraryDir = Path.GetFullPath(libraryDirectory);
        var patched = ResolvePatchedPath(profile, libraryDir, StagingDirectory(profile, gameDir));

        return patched is null ? false : File.Exists(patched);
    }

    public static string MarkerPath(InstallerProfile profile, string gameDirectory)
    {
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(profile.Id)));
        return Path.Combine(Path.GetFullPath(gameDirectory), ".relib", "installer", id + ".done");
    }

    public static string MarkerContent(string installerJarPath, InstallerProfile profile)
    {
        using var stream = File.OpenRead(installerJarPath);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return hash + "\n" + profile.Id;
    }

    /// <summary>Extract every data file the installer bundles (for example
    /// <c>/data/client.lzma</c>) into the plan's staging paths.</summary>
    public static async Task ExtractDataFilesAsync(
        InstallerPlan plan, string installerJarPath, CancellationToken ct)
    {
        if (plan.DataFiles.Count == 0)
            return;

        using var archive = await ZipFile.OpenReadAsync(installerJarPath, ct).ConfigureAwait(false);
        foreach (var file in plan.DataFiles)
        {
            ct.ThrowIfCancellationRequested();
            var entry = archive.GetEntry(file.EntryName)
                ?? throw new InstallerProcessorException(
                    $"Installer archive has no '{file.EntryName}' entry the processors need.");

            Directory.CreateDirectory(Path.GetDirectoryName(file.DestinationPath)!);
            var temp = file.DestinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var source = await entry.OpenAsync(ct).ConfigureAwait(false);
                await using (source.ConfigureAwait(false))
                {
                    using var destination = File.Create(temp);
                    await source.CopyToAsync(destination, ct).ConfigureAwait(false);
                }

                File.Move(temp, file.DestinationPath, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { /* best effort */ }
                catch (UnauthorizedAccessException) { /* best effort */ }
            }
        }
    }

    public static bool OutputsMatch(PlannedProcessor processor)
    {
        // No declared outputs means "cannot prove it already ran"; only an explicit output set
        // can short-circuit a processor. Returning true here skipped every mapping/patch step.
        if (processor.Outputs.Count == 0)
            return false;

        foreach (var output in processor.Outputs)
        {
            if (!File.Exists(output.Path))
                return false;
            if (output.Sha1 is null)
                continue;

            using var stream = File.OpenRead(output.Path);
            var actual = Convert.ToHexStringLower(SHA1.HashData(stream));
            if (!string.Equals(actual, output.Sha1, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    public static void VerifyOutputs(PlannedProcessor processor)
    {
        foreach (var output in processor.Outputs)
        {
            if (!File.Exists(output.Path))
                throw new InstallerProcessorException(
                    $"Processor '{processor.Name}' did not produce {output.Path}.");

            if (output.Sha1 is null)
                continue;

            using var stream = File.OpenRead(output.Path);
            var actual = Convert.ToHexStringLower(SHA1.HashData(stream));
            if (!string.Equals(actual, output.Sha1, StringComparison.OrdinalIgnoreCase))
            {
                throw new InstallerProcessorException(
                    $"Processor '{processor.Name}' produced {output.Path} with SHA-1 {actual}, " +
                    $"but the installer declared {output.Sha1}.");
            }
        }
    }

    private static (Dictionary<string, string> Data, List<PlannedDataFile> Files) ResolveData(
        InstallerProfile profile,
        string gameDir,
        string libraryDir,
        string minecraftVersion,
        string installerJarPath,
        string staging)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        var files = new List<PlannedDataFile>();

        foreach (var (key, value) in profile.Data)
        {
            var client = value.Client;
            if (string.IsNullOrWhiteSpace(client))
                continue;

            if (IsLibraryReference(client))
            {
                data[key] = LibraryPath(client[1..^1], libraryDir);
            }
            else if (IsLiteral(client))
            {
                data[key] = client[1..^1];
            }
            else
            {
                var entry = client.TrimStart('/');
                var destination = SafePath.ResolveWithinRoot(staging, entry);
                data[key] = destination;
                files.Add(new PlannedDataFile(entry, destination));
            }
        }

        // The installer puts these after the profile's data map, so they win a name collision:
        // MINECRAFT_JAR, ROOT and LIBRARY_DIR are paths the launcher, not the profile, owns.
        data["ROOT"] = gameDir;
        data["LIBRARY_DIR"] = libraryDir;
        data["INSTALLER"] = installerJarPath;
        data["MINECRAFT_JAR"] = Path.Combine(gameDir, minecraftVersion + ".jar");
        data["MINECRAFT_VERSION"] = minecraftVersion;
        data["SIDE"] = "client";

        return (data, files);
    }

    private static string? ResolvePatchedPath(
        InstallerProfile profile,
        string libraryDir,
        string staging)
    {
        if (!profile.Data.TryGetValue("PATCHED", out var patched)
            || string.IsNullOrWhiteSpace(patched.Client))
        {
            return null;
        }

        var value = patched.Client;
        if (IsLibraryReference(value))
            return LibraryPath(value[1..^1], libraryDir);
        if (IsLiteral(value))
            return value[1..^1];
        return SafePath.ResolveWithinRoot(staging, value.TrimStart('/'));
    }

    private static string Expand(
        string argument, IReadOnlyDictionary<string, string> data, string libraryDir)
    {
        if (IsLibraryReference(argument))
            return LibraryPath(argument[1..^1], libraryDir);
        if (IsLiteral(argument))
            return argument[1..^1];

        return Token.Replace(argument, match =>
        {
            var name = match.Groups["name"].Value;
            if (!data.TryGetValue(name, out var value))
                throw new InstallerProcessorException(
                    $"Installer processor argument references unknown data value '{{{name}}}'.");
            return value;
        });
    }

    private static string? ExpandDigest(
        string value, IReadOnlyDictionary<string, string> data, string libraryDir)
    {
        var expanded = Expand(value, data, libraryDir).Trim();
        return expanded.Length == 40 && expanded.All(char.IsAsciiHexDigit)
            ? expanded.ToLowerInvariant()
            : null;
    }

    private static bool IsLibraryReference(string value) =>
        value.Length >= 2 && value[0] == '[' && value[^1] == ']';

    private static bool IsLiteral(string value) =>
        value.Length >= 2 && value[0] == '\'' && value[^1] == '\'';

    private static string LibraryPath(string coordinate, string libraryDir)
    {
        try
        {
            return Path.GetFullPath(Path.Combine(
                libraryDir, MavenCoordinate.ToRelativePath(coordinate)));
        }
        catch (ArgumentException ex)
        {
            throw new InstallerProcessorException(
                $"Installer published an invalid Maven coordinate '{coordinate}'.", ex);
        }
    }

    private static string StagingDirectory(InstallerProfile profile, string gameDir)
    {
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(profile.Id)));
        return Path.Combine(gameDir, StagingDirectoryName, id);
    }

    private static string ReadMainClass(string jarPath)
    {
        using var archive = ZipFile.OpenRead(jarPath);
        var entry = archive.GetEntry("META-INF/MANIFEST.MF")
            ?? throw new InstallerProcessorException(
                $"Processor JAR has no manifest: {jarPath}");
        using var reader = new StreamReader(entry.Open());
        string? currentKey = null;
        var value = new StringBuilder();

        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && line[0] == ' ')
            {
                if (currentKey != null)
                    value.Append(line, 1, line.Length - 1);
                continue;
            }

            if (currentKey == "Main-Class")
                return value.ToString().Trim();

            currentKey = null;
            value.Clear();
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
                continue;

            currentKey = line[..colon];
            if (currentKey == "Main-Class")
                value.Append(line[(colon + 1)..].TrimStart());
        }

        if (currentKey == "Main-Class" && value.Length > 0)
            return value.ToString().Trim();

        throw new InstallerProcessorException(
            $"Processor JAR manifest has no Main-Class: {jarPath}");
    }
}
