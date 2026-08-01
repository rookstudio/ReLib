using PublicApiGenerator;

namespace ReLib.ApprovalTests;

/// <summary>Locks the public API of the ReLib facade assembly against accidental drift.
/// Any change to the public surface fails this test and requires a deliberate update
/// to the approved file (modeled on Serilog's ApiApprovalTests).</summary>
public class PublicApiTests
{
    private const string ApprovedFileName = "ReLib.Facade.txt";
    private const string RegenerateEnvVar = "UPDATE_API_APPROVALS";

    /// <summary>The consumer-facing contract: ReLibClient, ReLibConfig, ReLibClientFactory.</summary>
    [Fact]
    public void ReLibFacadeApiIsStable()
    {
        var api = typeof(ReLib.ReLibClient).Assembly.GeneratePublicApi();

        if (Environment.GetEnvironmentVariable(RegenerateEnvVar) == "1")
        {
            var projectDir = FindProjectDir();
            Directory.CreateDirectory(Path.Combine(projectDir, "ApprovedApi"));
            File.WriteAllText(Path.Combine(projectDir, "ApprovedApi", ApprovedFileName), api);
            return;
        }

        var approvedPath = Path.Combine(AppContext.BaseDirectory, "ApprovedApi", ApprovedFileName);
        if (!File.Exists(approvedPath))
        {
            var receivedPath = Path.Combine(AppContext.BaseDirectory, "ApprovedApi", "ReLib.Facade.received.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(receivedPath)!);
            File.WriteAllText(receivedPath, api);
            Assert.Fail(
                $"No approved API file '{ApprovedFileName}'. Generated '{Path.GetFullPath(receivedPath)}'. " +
                $"Review it, commit it as ApprovedApi/{ApprovedFileName}, or rerun with {RegenerateEnvVar}=1.");
        }

        var approved = File.ReadAllText(approvedPath);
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
