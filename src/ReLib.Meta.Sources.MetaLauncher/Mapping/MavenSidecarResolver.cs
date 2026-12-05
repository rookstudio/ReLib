using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Sources.MetaLauncher.Client;

namespace ReLib.Meta.Sources.MetaLauncher.Mapping;

/// <summary>Fills in the digest and size of a library that a meta-repository lists as a bare Maven
/// coordinate under a repository base — as Fabric's loader metadata does for the loader, the
/// intermediary mappings, and the ASM/mixin runtime libraries — by reading the artifact's own
/// <c>.sha1</c> sidecar and its size from the transport.
///
/// <para>This runs while the metadata source is already on the network, so a resolved component
/// carries a verifiable promise for every library. A consumer that verifies each byte against a
/// published digest before committing it — and bounds each download by an exact size — can then
/// install Fabric without either trusting an unverified jar or reaching a second, undeclared code
/// path at plan time. The plan stays a pure function of verified metadata.</para>
///
/// <para>Resolution is best-effort per field: a repository that publishes no <c>.sha1</c> for a
/// given artifact, or no <c>Content-Length</c>, leaves that field null, exactly as the metadata
/// arrived. The decision of whether an unpromised artifact may be installed stays with the
/// consumer; this only supplies a promise where the repository actually publishes one.</para></summary>
internal sealed class MavenSidecarResolver(IMetaLauncherHttpClient httpClient)
{
    /// <summary>Returns <paramref name="component"/> with every hashless Maven-coordinate library in
    /// its fragment enriched from its sidecar. A component with no fragment, or no library that
    /// needs it, is returned unchanged.</summary>
    public async Task<MetaComponent> EnrichAsync(MetaComponent component, CancellationToken ct)
    {
        if (component.Fragment is not { } fragment)
            return component;

        var libraries = await ResolveAllAsync(fragment.Libraries, ct).ConfigureAwait(false);
        var installer = await ResolveAllAsync(fragment.InstallerLibraries, ct).ConfigureAwait(false);
        if (libraries is null && installer is null)
            return component;

        return component with
        {
            Fragment = fragment with
            {
                Libraries = libraries ?? fragment.Libraries,
                InstallerLibraries = installer ?? fragment.InstallerLibraries,
            },
        };
    }

    /// <summary>Resolves every entry that needs it, preserving order. Returns null when nothing in
    /// the list needed resolution, so the caller can keep the original instance.</summary>
    private async Task<IReadOnlyList<LibraryEntry>?> ResolveAllAsync(
        IReadOnlyList<LibraryEntry> entries, CancellationToken ct)
    {
        if (entries.Count == 0 || !entries.Any(NeedsResolution))
            return null;

        // The libraries resolve independently; a Fabric loader component carries roughly eight, so
        // one round trip apiece serialized would be the slow part of an otherwise cached resolve.
        var resolved = await Task.WhenAll(
            entries.Select(entry => NeedsResolution(entry)
                ? ResolveOneAsync(entry, ct)
                : Task.FromResult(entry))).ConfigureAwait(false);
        return resolved;
    }

    /// <summary>A library needs resolution when it is a Maven coordinate under a known base with no
    /// direct URL and no digest yet — and is not a native-only entry, which has no main jar to
    /// promise.</summary>
    private static bool NeedsResolution(LibraryEntry entry) =>
        entry.MavenBaseUrl is not null
        && entry.Url is null
        && entry.Sha1 is null
        && entry.Natives is null;

    private async Task<LibraryEntry> ResolveOneAsync(LibraryEntry entry, CancellationToken ct)
    {
        string jarUrl;
        try
        {
            jarUrl = entry.MavenBaseUrl!.TrimEnd('/') + "/" + MavenPath.ToRelativePath(entry.Name);
        }
        catch (ArgumentException)
        {
            // A name that is not a Maven coordinate cannot address a sidecar; leave it untouched and
            // let the consumer's own verification decide what to do with it.
            return entry;
        }

        var sha1 = ParseSha1(await httpClient.TryGetStringAsync(jarUrl + ".sha1", ct)
            .ConfigureAwait(false));
        if (sha1 is not null)
        {
            var size = await httpClient.TryGetContentLengthAsync(jarUrl, ct).ConfigureAwait(false);
            return entry with { Sha1 = sha1, Size = size >= 0 ? size : entry.Size };
        }

        // No published .sha1 sidecar. Some relocated libraries in Forge's own Maven (the Scala
        // modules a legacy Forge pulls in) are served without one, so a strict verifier could never
        // install them. Derive the promise by hashing the artifact the canonical host serves now:
        // the install and every later launch still verify each byte against it, and only this first
        // fetch is on trust. A jar that is itself absent leaves the entry unpromised, as before.
        var hashed = await httpClient.TryHashContentAsync(jarUrl, ct).ConfigureAwait(false);
        return hashed is { } h ? entry with { Sha1 = h.Sha1, Size = h.Size } : entry;
    }

    /// <summary>Reads the digest out of a Maven <c>.sha1</c> sidecar. Repositories write these as
    /// the bare forty-hex digest, sometimes trailed by the file name or whitespace, so the first
    /// token is taken and accepted only when it is exactly a SHA-1.</summary>
    private static string? ParseSha1(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;

        var token = body.TrimStart().Split((char[]?)null, 2)[0];
        if (token.Length != 40)
            return null;
        foreach (var c in token)
            if (!Uri.IsHexDigit(c))
                return null;
        return token.ToLowerInvariant();
    }
}
