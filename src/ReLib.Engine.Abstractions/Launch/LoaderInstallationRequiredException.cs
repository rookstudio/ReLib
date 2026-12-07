namespace ReLib.Engine.Abstractions.Launch;

/// <summary>A loader profile cannot start until its official installer has run once. Raised for
/// upstream Forge/NeoForge 1.13+ metadata, whose processors produce the patched client and
/// generated libraries the profile references. Use the meta-launcher source (ForgeWrapper runs
/// the installer at launch) or set <see cref="LaunchOptions.AllowPreinstalledLoader"/> after
/// running the official installer for this instance.</summary>
public sealed class LoaderInstallationRequiredException : InvalidOperationException
{
    /// <summary>Create the exception with a message naming the profile and the supported paths.</summary>
    public LoaderInstallationRequiredException(string message) : base(message) { }

    /// <summary>Create the exception with a message and an underlying cause.</summary>
    public LoaderInstallationRequiredException(string message, Exception innerException)
        : base(message, innerException) { }
}
