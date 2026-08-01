using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Engine.Abstractions.Placeholders;

namespace ReLib.Engine.Abstractions.Launch;

/// <summary>The finished shape of a Java invocation: the main class plus the fully assembled
/// JVM and game argument lists, ready to hand to a process launcher. Each element is one token;
/// nothing here is space-joined. The classpath/module-path are also reported as values so the
/// launch module can substitute any late-bound <c>${classpath}</c>/<c>${module_path}</c> tokens
/// that survived placeholder resolution — the strategy never touches tokens itself.</summary>
public sealed record LaunchInvocation
{
    /// <summary>Main class to execute.</summary>
    public required string MainClass { get; init; }

    /// <summary>Fully assembled JVM argument tokens.</summary>
    public required IReadOnlyList<string> JvmArguments { get; init; }

    /// <summary>Fully assembled game argument tokens.</summary>
    public required IReadOnlyList<string> GameArguments { get; init; }

    /// <summary>The classpath value used in this invocation (for late-bound substitution).</summary>
    public string? Classpath { get; init; }

    /// <summary>The module-path value, or null when no module libraries are declared.</summary>
    public string? ModulePath { get; init; }
}

/// <summary>Owns the loader-specific rules for turning a resolved profile into a concrete JVM
/// invocation — the classpath/module-path split, the <c>-D</c> system properties, and any
/// <c>--add-opens</c>/<c>--add-exports</c> a launch mechanism needs. One implementation per
/// <see cref="LaunchTier"/>. This is the single place launch semantics live; the executor and
/// the metadata mappers stay free of loader-specific argument knowledge.</summary>
public interface ILaunchTierStrategy
{
    /// <summary>The tier this strategy handles.</summary>
    LaunchTier Tier { get; }

    /// <summary>Assemble the final invocation. <paramref name="jvmArgs"/> and
    /// <paramref name="gameArgs"/> are already placeholder-resolved and trait-adjusted; the
    /// strategy prepends the classpath/module-path and any tier-specific flags, and may override
    /// the main class.</summary>
    LaunchInvocation Assemble(
        LaunchProfile profile,
        PlaceholderContext context,
        IReadOnlyList<string> jvmArgs,
        IReadOnlyList<string> gameArgs);
}
