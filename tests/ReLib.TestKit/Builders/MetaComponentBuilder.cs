namespace ReLib.TestKit.Builders;

using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;

/// <summary>Fluent builder for constructing test MetaComponent instances.</summary>
public sealed class MetaComponentBuilder
{
    private string _uid = "test.uid";
    private string _version = "1.0.0";
    private ComponentKind _kind = ComponentKind.Loader;
    private string _name = "Test";
    private int _order;
    private List<MetaRequirement> _requires = new();
    private List<MetaRequirement> _recommends = new();
    private List<string> _traits = new();
    private int _formatVersion = 1;
    private string? _mainClass;
    private LaunchTier? _tier;
    private string? _legacyArguments;
    private List<RuledArgument> _gameArguments = new();
    private List<RuledArgument> _jvmArguments = new();
    private List<LibraryEntry> _libraries = new();
    private List<LibraryEntry> _installerLibraries = new();
    private List<string> _tweakers = new();
    private List<string> _agents = new();
    private string? _launchTarget;
    private JavaRequirement? _javaRequirement;
    private AssetEntry? _assetEntry;
    private string? _releaseTime;
    private string? _releaseType;

    public MetaComponentBuilder WithUid(string uid) { _uid = uid; return this; }
    public MetaComponentBuilder WithVersion(string v) { _version = v; return this; }
    public MetaComponentBuilder WithName(string name) { _name = name; return this; }
    public MetaComponentBuilder WithKind(ComponentKind kind) { _kind = kind; return this; }
    public MetaComponentBuilder WithOrder(int order) { _order = order; return this; }
    public MetaComponentBuilder WithFormatVersion(int v) { _formatVersion = v; return this; }
    public MetaComponentBuilder WithRequires(params MetaRequirement[] reqs) { _requires.AddRange(reqs); return this; }
    public MetaComponentBuilder WithRecommends(params MetaRequirement[] reqs) { _recommends.AddRange(reqs); return this; }
    public MetaComponentBuilder WithTraits(params string[] traits) { _traits.AddRange(traits); return this; }
    public MetaComponentBuilder WithMainClass(string mc) { _mainClass = mc; return this; }
    public MetaComponentBuilder WithTier(LaunchTier tier) { _tier = tier; return this; }
    public MetaComponentBuilder WithLegacyArguments(string args) { _legacyArguments = args; return this; }
    public MetaComponentBuilder WithGameArguments(params string[] args) { _gameArguments.Add(new RuledArgument { Values = args }); return this; }
    public MetaComponentBuilder WithJvmArguments(params string[] args) { _jvmArguments.Add(new RuledArgument { Values = args }); return this; }
    public MetaComponentBuilder WithLibraries(params LibraryEntry[] libs) { _libraries.AddRange(libs); return this; }
    public MetaComponentBuilder WithInstallerLibraries(params LibraryEntry[] libs) { _installerLibraries.AddRange(libs); return this; }
    public MetaComponentBuilder WithTweakers(params string[] tweakers) { _tweakers.AddRange(tweakers); return this; }
    public MetaComponentBuilder WithAgents(params string[] agents) { _agents.AddRange(agents); return this; }
    public MetaComponentBuilder WithLaunchTarget(string target) { _launchTarget = target; return this; }
    public MetaComponentBuilder WithJavaRequirement(JavaRequirement? req) { _javaRequirement = req; return this; }
    public MetaComponentBuilder WithAssetEntry(AssetEntry? asset) { _assetEntry = asset; return this; }
    public MetaComponentBuilder WithReleaseTime(string time) { _releaseTime = time; return this; }
    public MetaComponentBuilder WithReleaseType(string type) { _releaseType = type; return this; }

    public MetaComponent Build()
    {
        var fragment = new LaunchFragment
        {
            MainClass = _mainClass,
            Tier = _tier,
            LegacyArguments = _legacyArguments,
            GameArguments = _gameArguments.AsReadOnly(),
            JvmArguments = _jvmArguments.AsReadOnly(),
            Libraries = _libraries.AsReadOnly(),
            InstallerLibraries = _installerLibraries.AsReadOnly(),
            Tweakers = _tweakers.AsReadOnly(),
            Agents = _agents.AsReadOnly(),
            LaunchTarget = _launchTarget,
        };

        return new MetaComponent
        {
            Uid = _uid,
            Version = _version,
            Kind = _kind,
            Name = _name,
            Order = _order,
            FormatVersion = _formatVersion,
            Requires = _requires.AsReadOnly(),
            Recommends = _recommends.AsReadOnly(),
            Traits = _traits.AsReadOnly(),
            JavaRequirement = _javaRequirement,
            AssetIndex = _assetEntry,
            Fragment = fragment,
            ReleaseTime = _releaseTime,
            ReleaseType = _releaseType,
        };
    }
}
