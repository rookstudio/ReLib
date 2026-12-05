using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Samples.ConsoleLauncher.Cli;
using ReLib.Samples.ConsoleLauncher.Launcher;

// ── Parse CLI ────────────────────────────────────────────
var opts = CliParser.Parse(args);
// Explicitly requested help is a deliverable — stdout, not stderr
if (opts.PrintHelp) { CliParser.PrintHelp(Console.Out); return 0; }

try
{
    // ── Create ReLib client ─────────────────────────────────
    // ReLibSetup also hands back the raw ReLibClientOptions + per-op PathsConfig so we
    // can reach the underlying IMetaSource (e.g. to list versions) and pass paths per call.
    using var client = ReLibSetup.CreateClient(opts, out var options, out var paths);
    var launchOptions = ReLibSetup.CreateLaunchOptions(opts);
    using var cts = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { cts.Cancel(); e.Cancel = true; };

    // ── List mode ───────────────────────────────────────────
    if (opts.Mode == LaunchMode.List)
    {
        var source = options.Meta.Source
            ?? throw new InvalidOperationException("No meta source configured.");
        var index = await source.GetIndexAsync(cts.Token);
        // Materialize once: the list is the deliverable of --list, so it goes to stdout
        // and may be piped (--list > versions.txt); progress/log lines stay on stderr.
        var versions = index
            .Where(r => r.Uid == WellKnownUids.Minecraft)
            .Select(r => r.Version)
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        // The version list is the machine deliverable of --list; keep the summary on
        // stderr so '--list > versions.txt' yields a clean plain list.
        Console.Error.WriteLine($"{versions.Length} Minecraft versions available:");
        foreach (var v in versions)
            Console.Out.WriteLine(v);
        return 0;
    }

    // ── Build roots ─────────────────────────────────────────
    var roots = LaunchPipeline.CreateRoots(opts);

    // ── Resolve ──────────────────────────────────────────────
    Console.Error.WriteLine($"Resolving {opts.McVersion}{(opts.Loader != null ? $" + {opts.Loader}" : "")} ...");
    var profile = await LaunchPipeline.ResolveProfileAsync(client, roots, cts.Token);
    Console.Error.WriteLine($"Resolved {profile.Libraries.Count} libraries (tier: {profile.Tier})");

    // ── Build context ────────────────────────────────────────
    var session = await LaunchPipeline.ResolveSessionAsync(client, cts.Token);
    var ctx = await LaunchPipeline.BuildContextAsync(
        client, profile, session, opts.McVersion, paths, launchOptions, cts.Token);

    // ── Print mode ───────────────────────────────────────────
    if (opts.Mode == LaunchMode.Print)
    {
        await LaunchPipeline.PrintCommand(client, profile, ctx);
        return 0;
    }

    // ── Install ──────────────────────────────────────────────
    Console.Error.WriteLine("Installing ...");
    await LaunchPipeline.InstallAsync(client, roots, paths, ct: cts.Token);
    Console.Error.WriteLine("Install complete.");

    // ── Launch ───────────────────────────────────────────────
    Console.Error.WriteLine();
    Console.Error.WriteLine("Starting game...");
    var result = await LaunchPipeline.LaunchAsync(client, profile, ctx, paths, launchOptions, cts.Token);
    Console.Error.WriteLine($"Game exited with code {result.ExitCode}");

    if (!string.IsNullOrEmpty(result.Stdout))
        Console.Error.WriteLine($"stdout: {result.Stdout[..Math.Min(result.Stdout.Length, 5000)]}");
    if (!string.IsNullOrEmpty(result.Stderr))
        Console.Error.WriteLine($"stderr: {result.Stderr[..Math.Min(result.Stderr.Length, 5000)]}");

    return result.ExitCode;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Cancelled.");
    return 130;
}
catch (ComponentNotFoundException ex)
{
    Console.Error.WriteLine($"Component not found: {ex.Uid} version '{ex.Version}'.");
    return 1;
}
catch (MetaSourceException ex)
{
    Console.Error.WriteLine($"Meta source error: {ex.Message}");
    return 1;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.GetType().Name}: {ex.Message}");
    return 1;
}
