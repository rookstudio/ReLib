using ReLib.Engine.Abstractions.Placeholders;
using System.Reflection;
using System.Text.RegularExpressions;

namespace ReLib.Engine.Placeholders;

/// <summary>Resolves ${placeholders} in argument strings.
///
/// Resolution order:
///   <c>extraPlaceholders</c> (caller-supplied overrides)
///   → canonical name → <see cref="PlaceholderContext"/> property
///   → alias → canonical name → <see cref="PlaceholderContext"/> property
///   → left as-is (unresolved)</summary>
internal sealed class PlaceholderResolver
{
    private static readonly Regex PlaceholderPattern = new(
        @"\$\{(?<name>[a-zA-Z_]+)\}",
        RegexOptions.Compiled);

    /// <summary>Canonical placeholder names and how to read them from context.</summary>
    private static readonly Dictionary<string, Func<PlaceholderContext, string?>> Canonical = new(StringComparer.Ordinal)
    {
        ["auth_player_name"] = static ctx => ctx.Player.Name,
        ["auth_uuid"] = static ctx => ctx.Player.Uuid,
        ["auth_access_token"] = static ctx => ctx.Player.AccessToken,
        ["auth_session"] = static ctx => ctx.Player.AccessToken != null ? $"token:{ctx.Player.AccessToken}:{ctx.Player.Uuid}" : null,
        ["user_type"] = static ctx => ctx.Player.UserType,
        ["user_properties"] = static ctx => ctx.Player.UserProperties,
        ["clientid"] = static ctx => ctx.Player.ClientId,
        ["version_name"] = static ctx => ctx.Version.Name,
        ["version_type"] = static ctx => ctx.Version.Type,
        ["game_directory"] = static ctx => ctx.GamePaths.GameDirectory,
        ["assets_root"] = static ctx => ctx.GamePaths.AssetsRoot,
        ["assets_index_name"] = static ctx => ctx.GamePaths.AssetsIndexName,
        ["launcher_name"] = static ctx => ctx.Launcher.Name,
        ["launcher_version"] = static ctx => ctx.Launcher.Version,
        ["natives_directory"] = static ctx => ctx.GamePaths.NativesDirectory,
        ["classpath"] = static ctx => ctx.GamePaths.Classpath,
        ["classpath_separator"] = static ctx => ctx.GamePaths.ClasspathSeparator,
        ["library_directory"] = static ctx => ctx.GamePaths.LibraryDirectory ?? ctx.GamePaths.GameDirectory,
        ["client_jar_path"] = static ctx => ctx.GamePaths.ClientJarPath,
        ["module_path"] = static ctx => ctx.GamePaths.ModulePath,
        ["forge_installer_path"] = static ctx => ctx.Runtime.ForgeInstallerPath,
        ["profile_id"] = static ctx => ctx.Version.ProfileId,
    };

    /// <summary>Fallback launcher name reported when the host never fills in
    /// <see cref="PlaceholderContext.Launcher"/>. Minecraft forwards
    /// <c>-Dminecraft.launcher.brand</c> to the session service, so it has to be a real word.</summary>
    private const string DefaultLauncherName = "ReLib";

    /// <summary>This library's own version, used as the <c>${launcher_version}</c> fallback.
    /// Build metadata after <c>+</c> is trimmed: the value ends up in a system property, and a
    /// commit hash there is noise.</summary>
    private static readonly string DefaultLauncherVersion = ReadLibraryVersion();

    /// <summary>Sensible defaults for placeholders that MUST always resolve.
    /// When the <see cref="PlaceholderContext"/> returns null for one of these,
    /// the default is used instead of leaking the literal <c>${name}</c> string.
    ///
    /// <para><c>launcher_name</c>/<c>launcher_version</c> are here because every 1.13+ version
    /// manifest declares <c>-Dminecraft.launcher.brand=${launcher_name}</c> and
    /// <c>-Dminecraft.launcher.version=${launcher_version}</c> unconditionally. A host that does
    /// not populate <see cref="PlaceholderContext.Launcher"/> would otherwise hand the JVM the
    /// literal text <c>${launcher_name}</c>. Hosts should still set their own identity — these
    /// are a floor, not a recommendation.</para>
    ///
    /// Placeholders <em>not</em> listed here (e.g. <c>classpath</c>, <c>module_path</c>)
    /// are intentionally late-bound — they stay unresolved until a tier strategy replaces
    /// them, so omitting them from this dictionary keeps the existing passthrough behaviour.</summary>
    private static readonly Dictionary<string, string> DefaultValues = new(StringComparer.Ordinal)
    {
        ["user_properties"] = "{}",
        // Every 1.13+ manifest declares --clientId ${clientid} unconditionally. An offline (or any
        // provider that supplies no client id) must still not hand the JVM the literal ${clientid};
        // the empty string is what the vanilla launcher itself passes for an absent telemetry id.
        ["clientid"] = "",
        ["version_type"] = "release",
        ["classpath_separator"] = Path.PathSeparator.ToString(),
        ["launcher_name"] = DefaultLauncherName,
        ["launcher_version"] = DefaultLauncherVersion,
    };

    /// <summary>Default alias → canonical-name map. Metadata sources that use different
    /// placeholder names for the same value add their aliases here. Merged with (but not
    /// overridden by) <c>aliasOverrides</c> passed to the constructor.</summary>
    private static readonly Dictionary<string, string> DefaultAliases = new(StringComparer.Ordinal)
    {
        ["auth_player_uuid"] = "auth_uuid",
        ["auth_xuid"] = "auth_uuid",
        // Every Minecraft up to 1.7.2 spells --assetsDir's value ${game_assets}; ${assets_root}
        // only appears from 1.7.10 on. Without this alias the legacy tier launches with a literal
        // "${game_assets}" as its assets directory and finds no sounds, music or language files.
        ["game_assets"] = "assets_root",
    };

    private readonly IReadOnlyDictionary<string, string>? _extraPlaceholders;
    private readonly IReadOnlyDictionary<string, string>? _aliasOverrides;

    /// <param name="extraPlaceholders">Additional placeholder mappings merged into defaults.
    /// Takes precedence over built-in canonical names. Use for metadata-source-specific
    /// placeholders (e.g. <c>profile_id</c>).</param>
    /// <param name="aliasOverrides">Alias → canonical-name overrides. When a metadata source
    /// uses non-standard placeholder names, map them to canonical names here instead of
    /// adding them to the built-in alias table.</param>
    public PlaceholderResolver(
        IReadOnlyDictionary<string, string>? extraPlaceholders = null,
        IReadOnlyDictionary<string, string>? aliasOverrides = null)
    {
        _extraPlaceholders = extraPlaceholders;
        _aliasOverrides = aliasOverrides;
    }

    /// <summary>Resolve placeholders in a single argument string.</summary>
    public string Resolve(string argument, PlaceholderContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        return PlaceholderPattern.Replace(argument, match =>
        {
            var name = match.Groups["name"].Value;

            // 1. Extra placeholders (highest priority — caller-supplied)
            if (_extraPlaceholders?.TryGetValue(name, out var extra) == true)
                return extra;

            // 2. Canonical name → context property
            if (Canonical.TryGetValue(name, out var accessor))
                return accessor(context) ?? DefaultValues.GetValueOrDefault(name) ?? match.Value;

            // 3. Alias → canonical name (defaults merged with overrides)
            var resolved = ResolveAlias(name);
            if (resolved != null)
                return resolved(context) ?? DefaultValues.GetValueOrDefault(name) ?? match.Value;

            return match.Value;
        });
    }

    /// <summary>Resolve placeholders across a list of argument strings.</summary>
    public IReadOnlyList<string> ResolveAll(IEnumerable<string> arguments, PlaceholderContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));

        return arguments?.Select(arg => Resolve(arg, context)).ToList().AsReadOnly()
               ?? throw new ArgumentNullException(nameof(arguments));
    }

    /// <summary>Resolve placeholders in a legacy single-string argument block.</summary>
    public string ResolveLegacy(string legacyArgs, PlaceholderContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));
        if (legacyArgs == null)
            throw new ArgumentNullException(nameof(legacyArgs));

        return Resolve(legacyArgs, context);
    }

    private static string ReadLibraryVersion()
    {
        var informational = typeof(PlaceholderResolver).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (!string.IsNullOrEmpty(informational))
        {
            var plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus >= 0 ? informational[..plus] : informational;
        }

        return typeof(PlaceholderResolver).Assembly.GetName().Version?.ToString() ?? "0.0.0";
    }

    private Func<PlaceholderContext, string?>? ResolveAlias(string name)
    {
        // Check overrides first (caller-supplied aliases take precedence)
        if (_aliasOverrides?.TryGetValue(name, out var overridden) == true)
            return Canonical.GetValueOrDefault(overridden);

        // Fall back to built-in aliases
        return DefaultAliases.TryGetValue(name, out var canonical)
            ? Canonical.GetValueOrDefault(canonical)
            : null;
    }
}
