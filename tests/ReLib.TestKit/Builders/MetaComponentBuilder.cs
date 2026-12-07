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
    private List<LibraryEntry> _moduleLibraries = new();
    private List<string> _tweakers = new();
    private List<string> _agents = new();
    private string? _launchTarget;
    private bool _requiresInstallerProcessing;
    private JavaRequirement? _javaRequirement;
    private AssetEntry? _assetEntry;
    private string? _releaseTime;
    private string? _releaseType;
    private string? _mainJarUrl;
    private string? _mainJarSha1;
    private long? _mainJarSize;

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

    /// <summary>Add a game argument that carries OS/feature rules — the shape 1.13+ manifests use
    /// for <c>--demo</c> and <c>--width/--height</c>. The <c>params string[]</c> overload cannot
    /// express rules.</summary>
    public MetaComponentBuilder WithRuledGameArgument(RuledArgument arg) { _gameArguments.Add(arg); return this; }

    /// <summary>Add a JVM argument that carries OS/feature rules — the shape 1.13+ manifests use
    /// for the Windows heap-dump flag and macOS <c>-XstartOnFirstThread</c>.</summary>
    public MetaComponentBuilder WithRuledJvmArgument(RuledArgument arg) { _jvmArguments.Add(arg); return this; }
    public MetaComponentBuilder WithLibraries(params LibraryEntry[] libs) { _libraries.AddRange(libs); return this; }
    public MetaComponentBuilder WithInstallerLibraries(params LibraryEntry[] libs) { _installerLibraries.AddRange(libs); return this; }
    public MetaComponentBuilder WithModuleLibraries(params LibraryEntry[] libs) { _moduleLibraries.AddRange(libs); return this; }
    public MetaComponentBuilder WithTweakers(params string[] tweakers) { _tweakers.AddRange(tweakers); return this; }
    public MetaComponentBuilder WithAgents(params string[] agents) { _agents.AddRange(agents); return this; }
    public MetaComponentBuilder WithLaunchTarget(string target) { _launchTarget = target; return this; }
    public MetaComponentBuilder WithRequiresInstallerProcessing(bool required = true) { _requiresInstallerProcessing = required; return this; }
    public MetaComponentBuilder WithJavaRequirement(JavaRequirement? req) { _javaRequirement = req; return this; }
    public MetaComponentBuilder WithAssetEntry(AssetEntry? asset) { _assetEntry = asset; return this; }
    public MetaComponentBuilder WithReleaseTime(string time) { _releaseTime = time; return this; }
    public MetaComponentBuilder WithReleaseType(string type) { _releaseType = type; return this; }
    public MetaComponentBuilder WithMainJarUrl(string? url) { _mainJarUrl = url; return this; }
    public MetaComponentBuilder WithMainJarSha1(string? sha1) { _mainJarSha1 = sha1; return this; }
    public MetaComponentBuilder WithMainJarSize(long? size) { _mainJarSize = size; return this; }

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
            ModuleLibraries = _moduleLibraries.AsReadOnly(),
            Tweakers = _tweakers.AsReadOnly(),
            Agents = _agents.AsReadOnly(),
            LaunchTarget = _launchTarget,
            RequiresInstallerProcessing = _requiresInstallerProcessing,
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
            MainJarUrl = _mainJarUrl,
            MainJarSha1 = _mainJarSha1,
            MainJarSize = _mainJarSize,
            Fragment = fragment,
            ReleaseTime = _releaseTime,
            ReleaseType = _releaseType,
        };
    }
}
