using ReLib.Mods.Metadata;

namespace ReLib.Mods.Providers.Modrinth.Tests.Metadata;

/// <summary>
/// Integration tests that verify <see cref="JarMetadataReader"/> against
/// real mod JARs downloaded from Modrinth.
/// Covers Minecraft versions 1.14.4 through 26.2 across Fabric, Forge, NeoForge, and Quilt.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RealModJarMetadataTests : IClassFixture<DownloadedModsFixture>
{
    private readonly DownloadedModsFixture _fixture;

    public RealModJarMetadataTests(DownloadedModsFixture fixture)
    {
        _fixture = fixture;
    }

    public static IReadOnlyList<object[]> TestData =>
        DownloadedModsFixture.TestCases.Select(tc => new object[] { tc }).ToArray();

    [Theory]
    [MemberData(nameof(TestData))]
    public async Task VerifyModMetadata(ModTestCase tc)
    {
        if (!_fixture.CachedJars.TryGetValue(tc.CacheKey, out var jarPath))
        {
            if (_fixture.FailedSlugs.Contains(tc.CacheKey))
                Assert.Fail($"Download failed for '{tc}' — check network / Modrinth availability.");

            Assert.Fail($"No cache entry for '{tc}' — fixture may not have completed initialization.");
        }

        var meta = await JarMetadataReader.ReadAsync(jarPath);

        // Entries with ExpectedNamePrefix starting with "(none" are expected to have
        // no parseable metadata (e.g. pre-Forge ModLoader mods with no metadata files).
        if (tc.ExpectedNamePrefix.StartsWith("(none", StringComparison.Ordinal))
        {
            Assert.Null(meta);
            return;
        }

        Assert.NotNull(meta);
        Assert.Contains(tc.ExpectedNamePrefix, meta.Name, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(meta.Version);
        Assert.NotEmpty(meta.Version);
    }
}
