using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Installer;
using ReLib.Engine.Java.Sources;

namespace ReLib;

/// <summary>Constructs ReLib's built-in managed Java runtime sources individually, so a consumer can
/// select a single vendor or impose its own ordering instead of taking the default Mojang→Adoptium
/// chain <see cref="ReLibClientFactory"/> wires when <see cref="JavaConfig.RuntimeSource"/> is left
/// null. Each returned source is the same implementation the default chain uses; assign one — or a
/// composition of several — to <see cref="JavaConfig.RuntimeSource"/> to override the default.</summary>
public static class JavaRuntimeSources
{
    /// <summary>The Mojang per-file runtime source: it reads Mojang's runtime manifest and verifies
    /// each file against the SHA-1 the manifest publishes. Owns a default parallel download pipeline
    /// over <paramref name="http"/>.</summary>
    /// <param name="http">HttpClient used for manifest and file requests.</param>
    /// <param name="loggerFactory">Optional logger factory; a null one logs nowhere.</param>
    public static IJavaRuntimeSource Mojang(HttpClient http, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        var factory = loggerFactory ?? NullLoggerFactory.Instance;
        var installer = new ParallelGameInstaller(
            http, logger: factory.CreateLogger<ParallelGameInstaller>());
        return new MojangJavaRuntimeSource(http, installer);
    }

    /// <summary>The Adoptium (Eclipse Temurin) runtime source: it queries the Adoptium v3 API for a
    /// single archive and verifies it against the SHA-256 the API publishes beside the download link.</summary>
    /// <param name="http">HttpClient used for Adoptium API and download requests.</param>
    /// <param name="loggerFactory">Optional logger factory; wiring one is how an archive Adoptium
    /// published no checksum for becomes visible rather than silently trusted.</param>
    public static IJavaRuntimeSource Adoptium(HttpClient http, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        var factory = loggerFactory ?? NullLoggerFactory.Instance;
        return new AdoptiumJavaRuntimeSource(
            http, logger: factory.CreateLogger<AdoptiumJavaRuntimeSource>());
    }
}
