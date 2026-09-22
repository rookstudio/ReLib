using System.Text.Json.Serialization;

namespace ReLib.Meta.Abstractions.Versioning;

/// <summary>Format schema version. Observed values: 1 (meta-launcher).</summary>
[JsonConverter(typeof(SchemaVersionJsonConverter))]
public readonly record struct SchemaVersion
{
    /// <summary>The schema version number (always ≥ 1).</summary>
    public int Value { get; }

    /// <param name="value">Schema version number; must be ≥ 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">When <paramref name="value"/> is &lt; 1.</exception>
    public SchemaVersion(int value)
    {
        if (value < 1) throw new ArgumentOutOfRangeException(nameof(value));
        Value = value;
    }

    /// <summary>Implicit conversion from <see cref="int"/>.</summary>
    public static implicit operator SchemaVersion(int value) => new(value);

    /// <summary>Explicit conversion to <see cref="int"/>.</summary>
    public static explicit operator int(SchemaVersion sv) => sv.Value;
}
