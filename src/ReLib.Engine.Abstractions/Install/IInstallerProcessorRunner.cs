using ReLib.Engine.Abstractions.Process;

namespace ReLib.Engine.Abstractions.Install;

/// <summary>One Java invocation for an official loader installer processor. The engine resolves
/// data paths, classpath and output expectations; the runner only starts Java and returns the
/// captured result.</summary>
public sealed record InstallerProcessorRequest
{
    /// <summary>Java executable selected for the profile.</summary>
    public required string JavaPath { get; init; }

    /// <summary>Working directory for the processor (the instance/game directory).</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>Full processor classpath, already joined with the platform separator.</summary>
    public required string Classpath { get; init; }

    /// <summary>Processor main class read from its JAR manifest.</summary>
    public required string MainClass { get; init; }

    /// <summary>Expanded processor arguments.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Human-readable processor name for diagnostics.</summary>
    public string? Name { get; init; }
}

/// <summary>Runs official loader installer processors. The default implementation starts a
/// separate Java process; a launcher that supervises processes can replace it.</summary>
public interface IInstallerProcessorRunner
{
    /// <summary>Run one processor and wait for it. A non-zero exit is reported through
    /// <see cref="ProcessResult.Successful"/>; transport/start failures may throw.</summary>
    Task<ProcessResult> RunAsync(
        InstallerProcessorRequest request, CancellationToken ct = default);
}
