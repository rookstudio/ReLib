using System.Reflection;
using PublicApiGenerator;

namespace ReLib.ApprovalTests;

/// <summary>Locks the public API of every ReLib assembly against accidental drift.
/// Any change to a public surface fails the corresponding test and requires a deliberate
/// update to its approved file (modeled on Serilog's ApiApprovalTests).
/// The ReLib facade keeps its historical file name; every other assembly is enforced
/// under its own <c>{AssemblyName}.txt</c>. Empty files (implementation assemblies)
/// are the point: "no public API" is itself the approved contract.</summary>
public class PublicApiTests
{
    private const string RegenerateEnvVar = "UPDATE_API_APPROVALS";

    public static TheoryData<string, string> Assemblies => new()
    {
        { "ReLib.Facade.txt", "ReLib" },
        { "ReLib.Engine.Abstractions.txt", "ReLib.Engine.Abstractions" },
        { "ReLib.Engine.txt", "ReLib.Engine" },
        { "ReLib.Meta.Abstractions.txt", "ReLib.Meta.Abstractions" },
        { "ReLib.Meta.Resolution.txt", "ReLib.Meta.Resolution" },
        { "ReLib.Auth.Abstractions.txt", "ReLib.Auth.Abstractions" },
        { "ReLib.Auth.Offline.txt", "ReLib.Auth.Offline" },
        { "ReLib.Content.txt", "ReLib.Content" },
    };

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void AssemblyPublicApiIsStable(string approvedFileName, string assemblyName)
    {
        var assembly = Assembly.Load(new AssemblyName(assemblyName));
        // The repository stores approvals with LF and marks every text file eol=lf. Normalize both
        // sides because PublicApiGenerator uses AppendLine — CRLF on a Windows runner — and a
        // line-ending difference must not be reported as an API change.
        var api = assembly.GeneratePublicApi().ReplaceLineEndings("\n");

        if (Environment.GetEnvironmentVariable(RegenerateEnvVar) == "1")
        {
            var projectDir = FindProjectDir();
            Directory.CreateDirectory(Path.Combine(projectDir, "ApprovedApi"));
            File.WriteAllText(Path.Combine(projectDir, "ApprovedApi", approvedFileName), api);
            return;
        }

        var approvedPath = Path.Combine(AppContext.BaseDirectory, "ApprovedApi", approvedFileName);
        if (!File.Exists(approvedPath))
        {
            var receivedPath = Path.Combine(AppContext.BaseDirectory, "ApprovedApi", $"{Path.GetFileNameWithoutExtension(approvedFileName)}.received.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(receivedPath)!);
            File.WriteAllText(receivedPath, api);
            Assert.Fail(
                $"No approved API file '{approvedFileName}'. Generated '{Path.GetFullPath(receivedPath)}'. " +
                $"Review it, commit it as ApprovedApi/{approvedFileName}, or rerun with {RegenerateEnvVar}=1.");
        }

        var approved = File.ReadAllText(approvedPath).ReplaceLineEndings("\n");
        Assert.Equal(approved, api);
    }

    private static string FindProjectDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ReLib.ApprovalTests.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate ReLib.ApprovalTests project directory.");
    }
}
