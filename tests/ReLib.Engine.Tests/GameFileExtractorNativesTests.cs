using System.IO.Compression;
using FluentAssertions;
using ReLib.Engine.Installer;
using ReLib.Engine.Launch;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Tests;

public sealed class GameFileExtractorNativesTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(), "relib-natives-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExtractNativesAsync_RelativeTarget_ExtractsNative()
    {
        var librariesDir = Path.Combine(_tempDir, "libraries");
        var profile = CreateProfile(out var library);
        var nativePath = LibraryPathResolver.ResolveLocalPath(
            new LibraryEntry { Name = $"{library.Name}:{HostClassifier}" }, librariesDir);
        CreateNativeJar(nativePath, "nested/libsample.so");
        var relativeLibrariesDir = Path.GetRelativePath(
            Directory.GetCurrentDirectory(), librariesDir);
        var relativeNativesDir = Path.GetRelativePath(
            Directory.GetCurrentDirectory(), Path.Combine(_tempDir, "natives"));

        await GameFileExtractor.ExtractNativesAsync(
            profile, relativeLibrariesDir, relativeNativesDir, CancellationToken.None);

        File.Exists(Path.Combine(_tempDir, "natives", "libsample.so")).Should().BeTrue();
    }

    [Fact]
    public async Task ExtractNativesAsync_ModernStandaloneClassifier_ExtractsNative()
    {
        var librariesDir = Path.Combine(_tempDir, "libraries");
        var nativeName = $"org.lwjgl:lwjgl:3.3.3:{NativeClassifierSelection.ExpectedClassifier()}";
        var profile = new LaunchProfile
        {
            MainClass = "example.Main",
            Libraries =
            [
                new LibraryEntry { Name = nativeName, Sha1 = new string('a', 40) },
            ],
        };
        var nativePath = LibraryPathResolver.ResolveLocalPath(
            new LibraryEntry { Name = nativeName }, librariesDir);
        CreateNativeJar(nativePath, "nested/libsample.so");

        await GameFileExtractor.ExtractNativesAsync(
            profile, librariesDir, Path.Combine(_tempDir, "natives"), CancellationToken.None);

        File.Exists(Path.Combine(_tempDir, "natives", "libsample.so")).Should().BeTrue();
    }

    [Fact]
    public async Task ExtractNativesAsync_MetaLauncherEmbeddedClassifier_ExtractsNative()
    {
        var librariesDir = Path.Combine(_tempDir, "libraries");
        var classifier = NativeClassifierSelection.ExpectedClassifier();
        var nativeName = $"org.lwjgl:lwjgl-{classifier}:3.3.3";
        var profile = new LaunchProfile
        {
            MainClass = "example.Main",
            Libraries =
            [
                new LibraryEntry { Name = nativeName, Sha1 = new string('b', 40) },
            ],
        };
        var nativePath = LibraryPathResolver.ResolveLocalPath(
            new LibraryEntry { Name = nativeName }, librariesDir);
        CreateNativeJar(nativePath, "nested/libsample.so");

        await GameFileExtractor.ExtractNativesAsync(
            profile, librariesDir, Path.Combine(_tempDir, "natives"), CancellationToken.None);

        File.Exists(Path.Combine(_tempDir, "natives", "libsample.so")).Should().BeTrue();
    }

    [Fact]
    public async Task ExtractNativesAsync_PreCancelled_PropagatesCancellation()
    {
        var profile = CreateProfile(out _);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => GameFileExtractor.ExtractNativesAsync(
            profile, Path.Combine(_tempDir, "libraries"), Path.Combine(_tempDir, "natives"), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best effort cleanup.
        }

        GC.SuppressFinalize(this);
    }

    private static LaunchProfile CreateProfile(out LibraryEntry library)
    {
        library = new LibraryEntry
        {
            Name = "example:native:1.0",
            Natives = new NativeLibrarySpec
            {
                Natives = new Dictionary<string, string>
                {
                    [Platform.OsFamily(Platform.OsName)] = HostClassifier,
                },
            },
        };

        return new LaunchProfile { MainClass = "example.Main", Libraries = [library] };
    }

    private static string HostClassifier => "natives-test";

    private static void CreateNativeJar(string jarPath, string entryName)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(jarPath)!);
        using var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open());
        writer.Write("native");
    }
}
