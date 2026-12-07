using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Process;

namespace ReLib.Engine.Installer.Installers;

/// <summary>Default processor runner: a normal Java process with captured output. It deliberately
/// does not go through the game launch seam, so a custom game launcher cannot accidentally route
/// installer tooling through its process supervisor.</summary>
internal sealed class SystemInstallerProcessorRunner : IInstallerProcessorRunner
{
    private readonly ProcessLauncher _launcher;
    private readonly ILogger? _logger;

    public SystemInstallerProcessorRunner(ILogger<SystemInstallerProcessorRunner>? logger = null)
    {
        _logger = logger;
        _launcher = new ProcessLauncher();
    }

    public async Task<ProcessResult> RunAsync(
        InstallerProcessorRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var config = new ProcessLaunchConfig
        {
            JavaPath = request.JavaPath,
            MainClass = request.MainClass,
            JvmArguments = ["-cp", request.Classpath],
            GameArguments = request.Arguments,
            WorkingDirectory = request.WorkingDirectory,
            CaptureOutput = true,
        };

        var result = await _launcher.RunAsync(config, waitForExit: true, ct).ConfigureAwait(false);

        if (result.Successful)
        {
            _logger?.LogInformation("Installer processor {Processor} completed", request.Name);
        }
        else
        {
            _logger?.LogWarning(
                "Installer processor {Processor} exited {ExitCode}: {Error}",
                request.Name, result.ExitCode, result.ErrorMessage ?? result.Stderr);
        }

        return result;
    }
}
