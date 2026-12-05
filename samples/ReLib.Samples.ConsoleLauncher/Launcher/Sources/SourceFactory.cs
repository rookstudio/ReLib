using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.MetaLauncher;
using ReLib.Meta.Sources.MetaLauncher.Client;
using ReLib.Meta.Sources.Upstream.Loader;
using ReLib.Meta.Sources.Upstream.LiteLoader;
using ReLib.Meta.Sources.Upstream.LiteLoader.Client;
using ReLib.Meta.Sources.Upstream.Mojang;
using ReLib.Meta.Sources.Upstream.Mojang.Client;

namespace ReLib.Samples.ConsoleLauncher.Launcher.Sources;

using Cli;

/// <summary>Creates an <see cref="IMetaSource"/> based on the selected <see cref="SourceKind"/>.
/// Disk caching is applied by ReLibClientFactory (see <c>ReLibClientOptions.Meta.CacheDirectory</c>),
/// so no wrapping is needed here.</summary>
internal static class SourceFactory
{
    /// <summary>Create an <see cref="IMetaSource"/> for the given kind.</summary>
    public static IMetaSource CreateSource(SourceKind kind, HttpClient http)
    {
        return kind switch
        {
            SourceKind.Prism => CreateMetaLauncherSource(http),
            SourceKind.Mojang => CreateMojangSource(http),
            SourceKind.Upstream => CreateUpstreamSource(http),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    private static IMetaSource CreateMetaLauncherSource(HttpClient http)
    {
        var client = new MetaLauncherHttpClient(http);
        return new MetaLauncherSource(client);
    }

    private static IMetaSource CreateMojangSource(HttpClient http)
    {
        var client = new PistonMetaClient(http);
        return new MojangUpstreamSource(client);
    }

    /// <summary>Mojang piston-meta (game) + every upstream loader API.
    /// Used to test the knot (Fabric/Quilt) and maven (Forge/NeoForge) loader shapes against
    /// live metadata. Requires a loader root passed via <c>--loader uid:version</c>.</summary>
    private static IMetaSource CreateUpstreamSource(HttpClient http)
    {
        // ReLib's internal CompositeMetaSource is not public API — this local decorator
        // is the copy-paste equivalent: first index wins, first component match wins.
        return new CompositeSource(new IMetaSource[]
        {
            new MojangUpstreamSource(new PistonMetaClient(http)),
            new UpstreamLoaderSource(LoaderData.Fabric(), http),
            new UpstreamLoaderSource(LoaderData.Quilt(), http),
            new UpstreamLoaderSource(LoaderData.Forge(), http),
            new UpstreamLoaderSource(LoaderData.NeoForge(), http),
            new LiteLoaderMetaSource(new LiteLoaderClient(http)),
        });
    }

    /// <summary>Local composite decorator (see CreateUpstreamSource for semantics).</summary>
    private sealed class CompositeSource : IMetaSource
    {
        private readonly IReadOnlyList<IMetaSource> _sources;

        public CompositeSource(IEnumerable<IMetaSource> sources) => _sources = sources.ToList().AsReadOnly();

        public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
        {
            foreach (var source in _sources)
            {
                var index = await source.GetIndexAsync(ct).ConfigureAwait(false);
                if (index.Count > 0)
                    return index;
            }
            return [];
        }

        public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
        {
            foreach (var source in _sources)
            {
                var component = await source.GetComponentAsync(uid, version, ct).ConfigureAwait(false);
                if (component != null)
                    return component;
            }
            return null;
        }
    }
}
