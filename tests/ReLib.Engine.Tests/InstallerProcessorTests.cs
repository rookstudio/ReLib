using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Installer.Installers;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;

namespace ReLib.Engine.Tests;

/// <summary>The installer processor path is what makes upstream Forge/NeoForge launchable.
/// These tests pin the official installer's expansion rules and the runner's idempotence.</summary>
public sealed class InstallerProcessorTests
{
    private const string ProcessorJarCoordinate =
        "net.minecraftforge:installertools:1.0";
    private const string ProcessorJarPath =
        "net/minecraftforge/installertools/1.0/installertools-1.0.jar";
    private const string DependencyCoordinate = "com.google:gson:1.0";
    private const string DependencyPath = "com/google/gson/1.0/gson-1.0.jar";
    private const string PatchCoordinate = "net.minecraftforge:forge:1.20.1-47.4.10:client";
    private const string PatchPath =
        "net/minecraftforge/forge/1.20.1-47.4.10/forge-1.20.1-47.4.10-client.jar";
    private const string InstallerCoordinate =
        "net.minecraftforge:forge:1.20.1-47.4.10:installer";
    private const string InstallerPath =
        "net/minecraftforge/forge/1.20.1-47.4.10/forge-1.20.1-47.4.10-installer.jar";

    private static string TempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "relib-processor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Cleanup(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    private static void CreateZip(string path, params (string Name, byte[] Content)[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            stream.Write(content);
        }
    }

    private static void CreateProcessorJar(string libraryDir, string coordinate, string relativePath, string mainClass)
    {
        var manifest = Encoding.UTF8.GetBytes(
            $"Manifest-Version: 1.0\nMain-Class: {mainClass}\n\n");
        CreateZip(Path.Combine(libraryDir, relativePath),
            ("META-INF/MANIFEST.MF", manifest),
            ("placeholder.txt", Encoding.UTF8.GetBytes("jar")));
        _ = coordinate;
    }

    private static InstallerProfile CreateProfile(byte[] patchBytes, byte[]? installerBytes = null)
    {
        var sha1 = Convert.ToHexStringLower(SHA1.HashData(patchBytes));
        _ = installerBytes;
        return new InstallerProfile
        {
            Id = "net.minecraftforge:1.20.1-47.4.10",
            Version = "1.20.1-forge-47.4.10",
            MinecraftVersion = "1.20.1",
            InstallerJar = LibraryEntry.FromDirectUrl(
                InstallerCoordinate, "https://example.invalid/installer.jar"),
            Data = new Dictionary<string, InstallerDataValue>(StringComparer.Ordinal)
            {
                ["BINPATCH"] = new() { Client = "/data/client.lzma" },
                ["MAPPINGS"] = new() { Client = "'literal-mappings'" },
                ["PATCHED"] = new() { Client = $"[{PatchCoordinate}]" },
                ["PATCHED_SHA"] = new() { Client = $"'{sha1}'" },
            },
            Processors =
            [
                new InstallerProcessor
                {
                    Jar = ProcessorJarCoordinate,
                    Classpath = [DependencyCoordinate],
                    Arguments =
                    [
                        "--input", "{MINECRAFT_JAR}",
                        "--root", "{ROOT}",
                        "--bin", "{BINPATCH}",
                        "--mapping", "{MAPPINGS}",
                        "--out", "{PATCHED}",
                        "--library", "{LIBRARY_DIR}",
                        "--installer", "{INSTALLER}",
                        "--side", "{SIDE}",
                        "--artifact", "[de.oceanlabs.mcp:mcp_config:1.20.1-20230612@zip]",
                    ],
                    Outputs = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["{PATCHED}"] = "'" + sha1 + "'",
                    },
                },
                new InstallerProcessor
                {
                    Sides = ["server"],
                    Jar = ProcessorJarCoordinate,
                    Arguments = ["server-only"],
                },
            ],
        };
    }

    private static string CreateFixtures(string gameDir, byte[] patchBytes, out string libraryDir, out string installerJar)
    {
        libraryDir = Path.Combine(gameDir, "libraries");
        installerJar = Path.Combine(libraryDir, InstallerPath);
        CreateProcessorJar(libraryDir, ProcessorJarCoordinate, ProcessorJarPath, "processor.Main");
        CreateProcessorJar(libraryDir, DependencyCoordinate, DependencyPath, "dependency.Main");
        CreateZip(installerJar,
            ("version.json", Encoding.UTF8.GetBytes("{}")),
            ("data/client.lzma", Encoding.UTF8.GetBytes("payload")));
        CreateZip(Path.Combine(libraryDir, PatchPath), ("patched.txt", patchBytes));
        return gameDir;
    }

    [Fact]
    public void Planner_ExpandsOfficialDataTokensAndSkipsServerProcessors()
    {
        var gameDir = TempDir();
        try
        {
            var patchBytes = Encoding.UTF8.GetBytes("patched-client");
            var profile = CreateProfile(patchBytes);
            CreateFixtures(gameDir, patchBytes, out var libraryDir, out var installerJar);

            var plan = InstallerProcessorPlanner.Create(
                profile, gameDir, libraryDir, "1.20.1", installerJar);

            plan.Processors.Should().HaveCount(1);
            var processor = plan.Processors[0];
            processor.MainClass.Should().Be("processor.Main");
            processor.Classpath.Should().Contain(Path.Combine(libraryDir, ProcessorJarPath));
            processor.Classpath.Should().Contain(Path.Combine(libraryDir, DependencyPath));
            processor.Arguments.Should().Contain(Path.Combine(gameDir, "1.20.1.jar"));
            processor.Arguments.Should().Contain(gameDir);
            processor.Arguments.Should().Contain(plan.DataFiles.Single().DestinationPath);
            processor.Arguments.Should().Contain("literal-mappings");
            processor.Arguments.Should().Contain(Path.Combine(libraryDir, PatchPath));
            processor.Arguments.Should().Contain(Path.Combine(libraryDir, "de/oceanlabs/mcp/mcp_config/1.20.1-20230612/mcp_config-1.20.1-20230612.zip"));
            processor.Arguments.Should().Contain("client");
            plan.PatchedPath.Should().Be(Path.Combine(libraryDir, PatchPath));
            plan.DataFiles.Should().ContainSingle(file => file.EntryName == "data/client.lzma");
        }
        finally
        {
            Cleanup(gameDir);
        }
    }

    [Fact]
    public async Task Planner_ExtractsInstallerDataFiles()
    {
        var gameDir = TempDir();
        try
        {
            var patchBytes = Encoding.UTF8.GetBytes("patched-client");
            var profile = CreateProfile(patchBytes);
            CreateFixtures(gameDir, patchBytes, out var libraryDir, out var installerJar);
            var plan = InstallerProcessorPlanner.Create(
                profile, gameDir, libraryDir, "1.20.1", installerJar);

            await InstallerProcessorPlanner.ExtractDataFilesAsync(plan, installerJar, CancellationToken.None);

            var file = plan.DataFiles.Should().ContainSingle().Subject;
            File.ReadAllText(file.DestinationPath).Should().Be("payload");
        }
        finally
        {
            Cleanup(gameDir);
        }
    }

    [Fact]
    public async Task Executor_RunsOnceThenUsesTheMarkerAndOutputDigest()
    {
        var gameDir = TempDir();
        try
        {
            var patchBytes = Encoding.UTF8.GetBytes("patched-client");
            var profile = CreateProfile(patchBytes);
            CreateFixtures(gameDir, patchBytes, out var libraryDir, out var installerJar);
            var runner = new WritingRunner(outputArgument: "--out", output: patchBytes);
            var executor = new InstallerProcessorExecutor(runner);

            await executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            runner.Calls.Should().Be(1);
            File.Exists(Path.Combine(libraryDir, PatchPath)).Should().BeTrue();

            await executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            runner.Calls.Should().Be(1, "the marker and valid output make a second install a no-op");
            InstallerProcessorPlanner.IsPrepared(profile, gameDir, libraryDir)
                .Should().BeTrue();
        }
        finally
        {
            Cleanup(gameDir);
        }
    }

    [Fact]
    public async Task Executor_ReportsAProcessorFailureWithItsOutput()
    {
        var gameDir = TempDir();
        try
        {
            var patchBytes = Encoding.UTF8.GetBytes("patched-client");
            var profile = CreateProfile(patchBytes);
            CreateFixtures(gameDir, patchBytes, out var libraryDir, out var installerJar);
            var runner = new FailingRunner();
            var executor = new InstallerProcessorExecutor(runner);

            var act = () => executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            (await act.Should().ThrowAsync<InstallerProcessorException>())
                .WithMessage("*exited with code 2*boom*");
            runner.Calls.Should().Be(1);
        }
        finally
        {
            Cleanup(gameDir);
        }
    }

    private sealed class WritingRunner(string outputArgument, byte[] output) : IInstallerProcessorRunner
    {
        public int Calls { get; private set; }

        public Task<ProcessResult> RunAsync(
            InstallerProcessorRequest request, CancellationToken ct = default)
        {
            Calls++;
            var arguments = request.Arguments.ToArray();
            var path = arguments[Array.IndexOf(arguments, outputArgument) + 1];
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, output);
            return Task.FromResult(new ProcessResult
            {
                Started = true,
                Successful = true,
                ExitCode = 0,
                Stdout = "ok",
                Stderr = "",
            });
        }
    }

    [Fact]
    public async Task Executor_RerunsWhenANonPatchedDeclaredOutputIsMissing()
    {
        var gameDir = TempDir();
        try
        {
            var patchBytes = Encoding.UTF8.GetBytes("patched-client");
            var extraBytes = Encoding.UTF8.GetBytes("extra-artifact");
            var libraryDir = Path.Combine(gameDir, "libraries");
            var extraPath = Path.Combine(libraryDir, "net/minecraftforge/extra/1.0/extra-1.0.jar");
            var extraSha1 = Convert.ToHexStringLower(SHA1.HashData(extraBytes));

            var profile = CreateProfile(patchBytes);
            var data = new Dictionary<string, InstallerDataValue>(profile.Data, StringComparer.Ordinal)
            {
                ["EXTRA"] = new() { Client = "'" + extraPath + "'" },
            };
            var processors = profile.Processors.ToArray();
            processors[0] = processors[0] with
            {
                Arguments = [.. processors[0].Arguments, "--extra", "{EXTRA}"],
                Outputs = new Dictionary<string, string>(processors[0].Outputs, StringComparer.Ordinal)
                {
                    ["{EXTRA}"] = "'" + extraSha1 + "'",
                },
            };
            profile = profile with { Data = data, Processors = processors };

            CreateFixtures(gameDir, patchBytes, out var fixtureLibraryDir, out var installerJar);
            fixtureLibraryDir.Should().Be(libraryDir);

            var runner = new MultiWritingRunner(
                ("--out", patchBytes), ("--extra", extraBytes));
            var executor = new InstallerProcessorExecutor(runner);

            await executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            runner.Calls.Should().Be(1);
            File.Exists(extraPath).Should().BeTrue();

            File.Delete(extraPath);

            await executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            runner.Calls.Should().Be(2,
                "a missing declared output must not be masked by the completion marker");
        }
        finally
        {
            Cleanup(gameDir);
        }
    }

    [Fact]
    public async Task Executor_RestoresAStagedDataFileMissingBehindTheMarker()
    {
        var gameDir = TempDir();
        try
        {
            var patchBytes = Encoding.UTF8.GetBytes("patched-client");
            var profile = CreateProfile(patchBytes);
            CreateFixtures(gameDir, patchBytes, out var libraryDir, out var installerJar);
            var runner = new WritingRunner(outputArgument: "--out", output: patchBytes);
            var executor = new InstallerProcessorExecutor(runner);

            await executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            runner.Calls.Should().Be(1);

            var plan = InstallerProcessorPlanner.Create(
                profile, gameDir, libraryDir, "1.20.1", installerJar);
            var dataFile = plan.DataFiles.Should().ContainSingle().Subject;
            File.Delete(dataFile.DestinationPath);

            await executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            // The outputs are still valid, so the processor itself is skipped; the point is that
            // the marker no longer short-circuits the whole plan before the data extraction.
            File.Exists(dataFile.DestinationPath).Should().BeTrue(
                "a missing staging file must not be masked by the completion marker");
        }
        finally
        {
            Cleanup(gameDir);
        }
    }

    private sealed class MultiWritingRunner(
        params (string Argument, byte[] Content)[] outputs) : IInstallerProcessorRunner
    {
        public int Calls { get; private set; }

        public Task<ProcessResult> RunAsync(
            InstallerProcessorRequest request, CancellationToken ct = default)
        {
            Calls++;
            var arguments = request.Arguments.ToArray();
            foreach (var (argument, content) in outputs)
            {
                var path = arguments[Array.IndexOf(arguments, argument) + 1];
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, content);
            }

            return Task.FromResult(new ProcessResult
            {
                Started = true,
                Successful = true,
                ExitCode = 0,
                Stdout = "ok",
                Stderr = "",
            });
        }
    }

    private sealed class FailingRunner : IInstallerProcessorRunner
    {
        public int Calls { get; private set; }

        public Task<ProcessResult> RunAsync(
            InstallerProcessorRequest request, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(new ProcessResult
            {
                Started = true,
                Successful = false,
                ExitCode = 2,
                Stdout = "",
                Stderr = "boom",
            });
        }
    }

    [Fact]
    public async Task ProcessorWithoutOutputs_IsStillRun()
    {
        var gameDir = TempDir();
        try
        {
            var patchBytes = Encoding.UTF8.GetBytes("patched-client");
            var profile = CreateProfile(patchBytes) with
            {
                Processors =
                [
                    new InstallerProcessor
                    {
                        Jar = ProcessorJarCoordinate,
                        Classpath = [DependencyCoordinate],
                        Arguments = ["--out", "{PATCHED}"],
                    },
                ],
            };
            CreateFixtures(gameDir, patchBytes, out var libraryDir, out var installerJar);
            var runner = new WritingRunner(outputArgument: "--out", output: patchBytes);
            var executor = new InstallerProcessorExecutor(runner);

            await executor.InstallAsync(
                profile, gameDir, libraryDir, "1.20.1", "/usr/bin/java", installerJar);

            runner.Calls.Should().Be(1,
                "no declared outputs is not proof that a processor already ran");
        }
        finally
        {
            Cleanup(gameDir);
        }
    }
}
