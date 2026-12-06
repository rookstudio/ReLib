using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java;
using ReLib.Engine.Installer;
namespace ReLib.Engine.Java.Sources;

/// <summary>Downloads Java runtimes from Mojang's official manifest.
/// Uses the per-file manifest format with SHA-1 verification via the <see cref="IGameInstaller"/>
/// download pipeline.</summary>
internal sealed class MojangJavaRuntimeSource : IJavaRuntimeSource
{
    private readonly HttpClient _http;
    private readonly IGameInstaller _fileInstaller;
    private readonly IJavaRuntimeManifestResolver _manifestResolver;

    /// <param name="http">HttpClient used for manifest and file requests.</param>
    /// <param name="fileInstaller">Install pipeline used to download and verify runtime files.</param>
    /// <param name="manifestResolver">Manifest resolver; defaults to a fresh Mojang resolver.</param>
    public MojangJavaRuntimeSource(
        HttpClient http,
        IGameInstaller fileInstaller,
        IJavaRuntimeManifestResolver? manifestResolver = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _fileInstaller = fileInstaller ?? throw new ArgumentNullException(nameof(fileInstaller));
        _manifestResolver = manifestResolver ?? new JavaRuntimeManifestResolver(http);
    }

    /// <summary>Describe a Mojang per-file runtime without fetching its file bodies.</summary>
    public async Task<JavaRuntimePlan?> DescribeAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
    {
        if (Resolve(requirement) is not { } resolved)
            return null;
        var (componentName, major) = resolved;

        var javaInfo = await _manifestResolver.FindComponentAsync(componentName, ct)
            .ConfigureAwait(false);
        if (javaInfo == null)
            return null;

        var files = await _manifestResolver.GetFilesAsync(javaInfo.ManifestUrl, ct)
            .ConfigureAwait(false);
        if (files.Count == 0)
            return null;

        var artifacts = files.Select(file => JavaRuntimePlanValidator.CreateMojangArtifact(file))
            .ToList();
        var executable = artifacts.FirstOrDefault(file =>
            file.Executable && IsJavaExecutable(file.RelativePath));
        if (executable == null)
            throw new InvalidDataException(
                $"Mojang runtime '{componentName}' has no executable Java binary.");

        return JavaRuntimePlanValidator.Validate(new JavaRuntimePlan
        {
            Provider = "mojang",
            RuntimeId = componentName,
            MajorVersion = major,
            Artifacts = artifacts,
            ExecutablePath = executable.RelativePath,
            ExecutableMode = executable.UnixMode ?? 0x1ED,
            Recipe = new JavaRuntimeTreeRecipe { Kind = JavaRuntimeTreeRecipeKind.Files },
        });
    }

    /// <summary>Install a Mojang runtime for the requirement; null when unavailable.</summary>
    public async Task<string?> TryInstallAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default)
    {
        if (Resolve(requirement) is not { } resolved)
            return null;
        var componentName = resolved.Component;

        JavaRuntimeInfo? javaInfo;
        try
        {
            javaInfo = await _manifestResolver.FindComponentAsync(componentName, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }

        if (javaInfo?.ManifestUrl == null)
            return null;

        try
        {
            var files = await GameFileExtractor.ExtractJavaRuntimeAsync(
                _manifestResolver, javaInfo, paths, ct).ConfigureAwait(false);

            var fileList = files.ToList();
            if (fileList.Count == 0)
                return null;

            await _fileInstaller.InstallAsync(
                fileList, fileProgress: fileProgress, byteProgress: byteProgress, ct: ct)
                .ConfigureAwait(false);

            var runtimeDir = paths.GetRuntimePath();
            return JavaBinaryFinder.FindInDirectory(runtimeDir);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return null;
        }
    }

    private static bool IsJavaExecutable(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals("java", StringComparison.OrdinalIgnoreCase)
            || name.Equals("java.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The true Java major each Mojang runtime component ships.</summary>
    private static readonly Dictionary<string, int> ComponentMajors = new(StringComparer.Ordinal)
    {
        ["jre-legacy"] = 8,
        ["java-runtime-alpha"] = 16,
        ["java-runtime-beta"] = 17,
        ["java-runtime-gamma"] = 17,
        ["java-runtime-gamma-snapshot"] = 17,
        ["java-runtime-delta"] = 21,
        // Minecraft 26.1 (the first calendar-numbered release) requires Java 25.
        ["java-runtime-epsilon"] = 25,
    };

    /// <summary>The canonical component that satisfies a requested Java major.</summary>
    private static readonly Dictionary<int, string> MajorComponents = new()
    {
        [8] = "jre-legacy",
        [16] = "java-runtime-alpha",
        [17] = "java-runtime-gamma",
        [21] = "java-runtime-delta",
        [25] = "java-runtime-epsilon",
    };

    /// <summary>Resolve the component and its true major together so the reported major
    /// always matches the runtime the component actually ships. Returns null when the
    /// requirement names an unknown component, requests an unknown major, or asks for a
    /// major that the named component cannot provide.</summary>
    private static (string Component, int Major)? Resolve(JavaRequirement requirement)
    {
        if (requirement.ComponentName is { } explicitName)
        {
            if (!ComponentMajors.TryGetValue(explicitName, out var componentMajor))
                return null;
            if (requirement.MajorVersions.Count > 0
                && !requirement.MajorVersions.Contains(componentMajor))
            {
                return null;
            }

            return (explicitName, componentMajor);
        }

        if (requirement.MajorVersions.Count == 0)
            return ("jre-legacy", ComponentMajors["jre-legacy"]);

        foreach (var major in requirement.MajorVersions)
        {
            if (MajorComponents.TryGetValue(major, out var component))
                return (component, major);
        }

        return null;
    }
}
