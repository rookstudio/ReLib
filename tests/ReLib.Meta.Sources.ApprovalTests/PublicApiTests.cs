using System.Reflection;
using PublicApiGenerator;

namespace ReLib_Meta_Sources.ApprovalTests;

public sealed class PublicApiTests
{
    public static TheoryData<string> Assemblies => new()
    {
        "ReLib.Meta.Sources.MetaLauncher",
        "ReLib.Meta.Sources.Upstream",
    };

    [Theory]
    [MemberData(nameof(Assemblies))]
    public void AssemblyPublicApiIsStable(string assemblyName)
    {
        var api = Assembly.Load(new AssemblyName(assemblyName)).GeneratePublicApi();
        var approvedPath = Path.Combine(AppContext.BaseDirectory, "ApprovedApi", $"{assemblyName}.txt");
        if (Environment.GetEnvironmentVariable("UPDATE_API_APPROVALS") == "1")
        {
            var projectDir = FindProjectDir();
            var outputPath = Path.Combine(projectDir, "ApprovedApi", $"{assemblyName}.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            File.WriteAllText(outputPath, api);
            return;
        }

        Assert.True(File.Exists(approvedPath), $"Missing API baseline: {approvedPath}");
        Assert.Equal(File.ReadAllText(approvedPath), api);
    }
    private static string FindProjectDir()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (directory.EnumerateFiles("*.ApprovalTests.csproj").Any())
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Could not locate approval test project.");
    }
}
