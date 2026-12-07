using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Components;

namespace ReLib.Engine.Installer.Installers;

/// <summary>Runs an <see cref="InstallerProfile"/>'s processors once. Completion is recorded in a
/// marker file keyed by the installer's content hash, so repeated installs do not re-run the
/// expensive mapping/patching chain, while a changed installer invalidates it.</summary>
internal sealed class InstallerProcessorExecutor
{
    private readonly IInstallerProcessorRunner _runner;
    private readonly ILogger? _logger;

    public InstallerProcessorExecutor(IInstallerProcessorRunner runner, ILogger? logger = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _logger = logger;
    }

    public async Task InstallAsync(
        InstallerProfile profile,
        string gameDirectory,
        string libraryDirectory,
        string minecraftVersion,
        string javaPath,
        string installerJarPath,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var gameDir = Path.GetFullPath(gameDirectory);
        var libraryDir = Path.GetFullPath(libraryDirectory);
        var installerPath = Path.GetFullPath(installerJarPath);
        var plan = InstallerProcessorPlanner.Create(
            profile, gameDir, libraryDir, minecraftVersion, installerPath);

        var markerContent = InstallerProcessorPlanner.MarkerContent(installerPath, profile);
        if (IsComplete(plan, markerContent))
        {
            _logger?.LogInformation(
                "Installer processors already completed for {Installer}; skipping.", profile.Id);
            return;
        }

        await InstallerProcessorPlanner.ExtractDataFilesAsync(plan, installerPath, ct)
            .ConfigureAwait(false);

        foreach (var processor in plan.Processors)
        {
            ct.ThrowIfCancellationRequested();

            if (InstallerProcessorPlanner.OutputsMatch(processor))
            {
                _logger?.LogDebug(
                    "Installer processor {Processor} outputs are already valid; skipping.",
                    processor.Name);
                continue;
            }

            // Generated artifacts live under library paths whose parent directories may not exist
            // yet (the client jar coordinate is not a downloaded library). Create them; the
            // official processors do not all do it themselves.
            foreach (var output in processor.Outputs)
                Directory.CreateDirectory(Path.GetDirectoryName(output.Path)!);

            _logger?.LogInformation("Running installer processor {Processor}", processor.Name);

            var request = new InstallerProcessorRequest
            {
                JavaPath = javaPath,
                WorkingDirectory = gameDir,
                Classpath = processor.Classpath,
                MainClass = processor.MainClass,
                Arguments = processor.Arguments,
                Name = processor.Name,
            };

            var result = await _runner.RunAsync(request, ct).ConfigureAwait(false);
            if (!result.Successful)
            {
                var detail = Truncate(result.Stderr ?? result.ErrorMessage ?? result.Stdout);
                throw new InstallerProcessorException(
                    $"Installer processor '{processor.Name}' exited with code {result.ExitCode}." +
                    (detail.Length > 0 ? " Output: " + detail : string.Empty));
            }

            InstallerProcessorPlanner.VerifyOutputs(processor);
        }

        if (plan.PatchedPath is { } patched && !File.Exists(patched))
        {
            throw new InstallerProcessorException(
                $"The installer processors completed but the patched client was not produced: {patched}");
        }

        WriteMarker(plan.MarkerPath, markerContent);
        _logger?.LogInformation("Installer processors completed for {Installer}.", profile.Id);
    }

    private static bool IsComplete(InstallerPlan plan, string expectedMarker)
    {
        try
        {
            if (!File.Exists(plan.MarkerPath))
                return false;

            if (!string.Equals(
                    File.ReadAllText(plan.MarkerPath), expectedMarker, StringComparison.Ordinal))
            {
                return false;
            }

            if (plan.PatchedPath is { } patched && !File.Exists(patched))
                return false;

            // The marker only proves the processor chain ran. If a staging file or any declared
            // processor output was deleted afterwards, launching would fail on the missing
            // artifact, so the whole chain must run again.
            foreach (var dataFile in plan.DataFiles)
            {
                if (!File.Exists(dataFile.DestinationPath))
                    return false;
            }

            foreach (var processor in plan.Processors)
            {
                // No declared outputs means the marker is the only proof; OutputsMatch returns
                // false for that case, so it must not invalidate the marker on its own.
                if (processor.Outputs.Count > 0 && !InstallerProcessorPlanner.OutputsMatch(processor))
                    return false;
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void WriteMarker(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException) { /* best effort */ }
            catch (UnauthorizedAccessException) { /* best effort */ }
        }
    }

    private static string Truncate(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty
        : text.Length <= 2000 ? text
        : text[^2000..];
}
