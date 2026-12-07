using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Launch;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Installer.Installers;

/// <summary>Maps the internal installer planner into the public, transcribable
/// <see cref="InstallerProcessingPlan"/> used by <c>DescribeInstallAsync</c>.</summary>
internal static class InstallerProcessingPlanDescriber
{
    public static InstallerProcessingPlan? Describe(
        LaunchProfile profile,
        string gameDirectory,
        string librariesDirectory,
        string minecraftVersion)
    {
        if (profile.Installer is not { } installer)
            return null;

        var gameDir = Path.GetFullPath(gameDirectory);
        var libraryDir = Path.GetFullPath(librariesDirectory);
        var installerJar = Path.GetFullPath(
            LibraryPathResolver.ResolveLocalPath(installer.InstallerJar, libraryDir));
        var described = InstallerProcessorPlanner.Describe(
            installer, gameDir, libraryDir, minecraftVersion, installerJar);

        return new InstallerProcessingPlan
        {
            InstallerJarPath = described.InstallerJarPath,
            WorkingDirectory = described.WorkingDirectory,
            MarkerPath = described.MarkerPath,
            PatchedClientPath = described.PatchedPath,
            Processors = described.Processors
                .Select(processor => new InstallerProcessorStep
                {
                    Name = processor.Name,
                    JarPath = processor.JarPath,
                    MainClass = processor.MainClass,
                    Classpath = processor.Classpath,
                    Arguments = processor.Arguments,
                    Outputs = processor.Outputs
                        .Select(output => new InstallerOutput
                        {
                            Path = output.Path,
                            Sha1 = output.Sha1,
                        })
                        .ToList(),
                })
                .ToList(),
            DataFiles = described.DataFiles
                .Select(file => new InstallerDataFile
                {
                    EntryName = file.EntryName,
                    DestinationPath = file.DestinationPath,
                })
                .ToList(),
        };
    }
}
