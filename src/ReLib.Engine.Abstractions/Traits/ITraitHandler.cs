namespace ReLib.Engine.Abstractions.Traits;

/// <summary>Applies known trait effects to JVM/game arguments.</summary>
public interface ITraitHandler
{
    /// <summary>Apply trait effects. Called at launch time.</summary>
    void Apply(IReadOnlySet<string> traits, List<string> jvmArgs, List<string> gameArgs);
}
