namespace ReLib.Meta.Abstractions.Components;

using Libraries;

/// <summary>One argument or group of argument values with optional OS/feature rules.
/// Used as intermediate representation in <see cref="LaunchFragment"/> — the rules are
/// evaluated at merge time by the <c>ProfileMerger</c> before the final flat
/// <see cref="Profiles.LaunchProfile"/> is produced.</summary>
public sealed record RuledArgument
{
    /// <summary>The argument value(s). A single flag is a one-element list;
    /// a flag+value pair (e.g. <c>["--width", "800"]</c>) has two.</summary>
    public required IReadOnlyList<string> Values { get; init; }

    /// <summary>OS/feature rules controlling whether this argument is included.
    /// Empty = always included ("allow" by convention).</summary>
    public IReadOnlyList<LaunchRule> Rules { get; init; } = [];

    /// <summary>Create a RuledArgument from an array of string values.</summary>
    public static RuledArgument FromValues(params string[] values) =>
        new() { Values = values.AsReadOnly() };

    /// <summary>Create a RuledArgument from an enumerable of string values.</summary>
    public static RuledArgument FromValues(IEnumerable<string> values) =>
        new() { Values = values.ToList().AsReadOnly() };
}
