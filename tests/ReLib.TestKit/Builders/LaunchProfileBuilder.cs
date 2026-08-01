namespace ReLib.TestKit.Builders;

using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;

/// <summary>Fluent builder for constructing test LaunchProfile instances.</summary>
public sealed class LaunchProfileBuilder
{
    private string _mainClass = "net.minecraft.client.main.Main";
    private List<string> _gameArguments = new();
    private List<string> _jvmArguments = new();
    private List<LibraryEntry> _libraries = new();
    private List<LibraryEntry> _installerLibraries = new();
    private List<LibraryEntry> _moduleLibraries = new();
    private HashSet<string> _traits = new();
    private AssetEntry? _assetEntry;
    private JavaRequirement? _javaRequirement;
    private List<string> _agents = new();
    private LaunchTier _tier = LaunchTier.Vanilla;

    public LaunchProfileBuilder WithMainClass(string mc) { _mainClass = mc; return this; }
    public LaunchProfileBuilder WithGameArguments(params string[] args) { _gameArguments.AddRange(args); return this; }
    public LaunchProfileBuilder WithJvmArguments(params string[] args) { _jvmArguments.AddRange(args); return this; }
    public LaunchProfileBuilder WithLibraries(params LibraryEntry[] libs) { _libraries.AddRange(libs); return this; }
    public LaunchProfileBuilder WithInstallerLibraries(params LibraryEntry[] libs) { _installerLibraries.AddRange(libs); return this; }
    public LaunchProfileBuilder WithModuleLibraries(params LibraryEntry[] libs) { _moduleLibraries.AddRange(libs); return this; }
    public LaunchProfileBuilder WithTraits(params string[] traits) { foreach (var t in traits) _traits.Add(t); return this; }
    public LaunchProfileBuilder WithAssetEntry(AssetEntry? asset) { _assetEntry = asset; return this; }
    public LaunchProfileBuilder WithJavaRequirement(JavaRequirement? req) { _javaRequirement = req; return this; }
    public LaunchProfileBuilder WithAgents(params string[] agents) { _agents.AddRange(agents); return this; }
    public LaunchProfileBuilder WithTier(LaunchTier tier) { _tier = tier; return this; }

    public LaunchProfile Build()
    {
        return new LaunchProfile
        {
            MainClass = _mainClass,
            GameArguments = _gameArguments.AsReadOnly(),
            JvmArguments = _jvmArguments.AsReadOnly(),
            Libraries = _libraries.AsReadOnly(),
            InstallerLibraries = _installerLibraries.AsReadOnly(),
            ModuleLibraries = _moduleLibraries.AsReadOnly(),
            Traits = _traits.AsReadOnly(),
            AssetIndex = _assetEntry,
            JavaRequirement = _javaRequirement,
            Agents = _agents.AsReadOnly(),
            Tier = _tier,
        };
    }
}
