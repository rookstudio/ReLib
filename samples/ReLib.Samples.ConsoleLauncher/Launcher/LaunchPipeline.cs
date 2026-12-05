using ReLib;
using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Process;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;

namespace ReLib.Samples.ConsoleLauncher.Launcher;

using Cli;

/// <summary>
/// REFERENCE: Orchestrates the full ReLib pipeline: resolve → context → install → launch.
/// Each stage is a separate static method so callers can skip or customise steps.
/// Paths and per-op options are supplied per call — the client holds no baked paths.
/// </summary>
internal static class LaunchPipeline
{
    /// <summary>Build the list of root component refs from CLI options.</summary>
    public static IReadOnlyList<MetaComponentRef> CreateRoots(CliOptions opts)
    {
        var roots = new List<MetaComponentRef>
        {
            new() { Uid = WellKnownUids.Minecraft, Version = opts.McVersion },
        };

        if (opts.Loader != null)
        {
            var parts = opts.Loader.Split(':', 2);
            if (parts.Length != 2)
                throw new ArgumentException(
                    $"Invalid --loader format: {opts.Loader} (expected uid:version)");

            roots.Add(new MetaComponentRef { Uid = parts[0], Version = parts[1] });
        }

        return roots.AsReadOnly();
    }

    /// <summary>Resolve a profile from root components.</summary>
    public static async Task<LaunchProfile> ResolveProfileAsync(
        ReLibClient client, IReadOnlyList<MetaComponentRef> roots, CancellationToken ct = default)
    {
        return await client.ResolveAsync(roots, ct: ct).ConfigureAwait(false);
    }

    /// <summary>Resolve an auth session from client config (session → authenticator → offline).</summary>
    public static Task<AuthSession> ResolveSessionAsync(
        ReLibClient client, CancellationToken ct = default)
    {
        return client.ResolveSessionAsync(ct);
    }

    /// <summary>Build a <see cref="PlaceholderContext"/> with auth placeholders and extras.</summary>
    public static Task<PlaceholderContext> BuildContextAsync(
        ReLibClient client, LaunchProfile profile, AuthSession session,
        string version, PathsConfig paths, LaunchOptions? options = null, CancellationToken ct = default)
    {
        return client.BuildContextAsync(profile, session, version, paths, options, ct);
    }

    /// <summary>Install all game files (libraries, assets, natives).</summary>
    public static async Task InstallAsync(
        ReLibClient client, IReadOnlyList<MetaComponentRef> roots,
        PathsConfig paths, InstallOptions? options = null, CancellationToken ct = default)
    {
        options ??= new InstallOptions
        {
            MaxConcurrentTasks = 10,
            MaxConcurrentDownloads = 6,
            DownloadRetryCount = 3,
        };
        await client.InstallAsync(roots, paths, options, ctx: ReLibClient.CreateDefaultEvaluationContext(), ct: ct)
            .ConfigureAwait(false);
    }

    /// <summary>Launch the game and return the process result.</summary>
    public static async Task<ProcessResult> LaunchAsync(
        ReLibClient client, LaunchProfile profile,
        PlaceholderContext context, PathsConfig paths,
        LaunchOptions? options = null, CancellationToken ct = default)
    {
        return await client.LaunchAsync(profile, context, paths, options, ct: ct).ConfigureAwait(false);
    }

    /// <summary>Print the resolved JVM command without launching (--print mode).
    /// The command already contains the resolved Java executable path
    /// (BuildCommandLineAsync resolves it through the engine's Java step).
    /// The command is the deliverable of --print — stdout, so it can be piped
    /// (--print > cmd.txt); the summary lines go with it.</summary>
    public static async Task PrintCommand(
        ReLibClient client, LaunchProfile profile, PlaceholderContext context, CancellationToken ct = default)
    {
        // The resolved JVM command is the deliverable of --print — stdout, so it can be
        // piped ('--print > cmd.txt'); the summary lines go to stderr so they never pollute it.
        Console.Error.WriteLine($"Tier:           {profile.Tier}");
        Console.Error.WriteLine($"Main class:     {profile.MainClass}");
        Console.Error.WriteLine($"Libraries:      {profile.Libraries.Count}");
        if (profile.JavaRequirement is { } javaReq)
        {
            var majors = string.Join("/", javaReq.MajorVersions);
            var name = javaReq.ComponentName ?? "any";
            Console.Error.WriteLine($"Java:           major {majors} ({name})");
        }
        Console.Out.WriteLine(await client.BuildCommandLineAsync(profile, context, ct));
    }
}
