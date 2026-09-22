using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Traits;

namespace ReLib.Engine.Traits;

/// <summary>Applies known trait effects to JVM/game arguments.</summary>
internal sealed class TraitApplier : ITraitHandler
{
    private readonly ILogger? _logger;

    /// <param name="logger">Optional logger.</param>
    public TraitApplier(ILogger<TraitApplier>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>Apply known trait effects to the JVM/game argument lists in place.</summary>
    public void Apply(IReadOnlySet<string> traits, List<string> jvmArgs, List<string> gameArgs)
    {
        if (traits == null || traits.Count == 0) return;

        foreach (var trait in traits)
        {
            switch (trait)
            {
                case "FirstThreadOnMacOS":
                    if (OperatingSystem.IsMacOS() && !jvmArgs.Contains("-XstartOnFirstThread"))
                        jvmArgs.Add("-XstartOnFirstThread");
                    break;

                case "FixUnicodeEncoding":
                    if (!OperatingSystem.IsWindows() && !jvmArgs.Contains("-Dfile.encoding=UTF-8"))
                        jvmArgs.Add("-Dfile.encoding=UTF-8");
                    break;

                case "IntelGraphicsFix":
                    if (!jvmArgs.Contains("-Dorg.lwjgl.opengl.Display.enableHighDPI=true"))
                        jvmArgs.Add("-Dorg.lwjgl.opengl.Display.enableHighDPI=true");
                    break;

                // ── Platform performance traits (not yet implemented) ──
                case "LinuxPriority":
                case "LinuxGameMode":
                case "LinuxMangohud":
                case "OpenJ9":
                    _logger?.LogDebug("Trait '{Trait}' is recognized but not yet implemented", trait);
                    break;

                // VR/discord presence traits — no JVM/game arg side effects
                case "XrInitial":
                case "XrDiscord":
                    break;

                default:
                    _logger?.LogDebug("Unknown trait '{Trait}' — ignored", trait);
                    break;
            }
        }
    }
}
