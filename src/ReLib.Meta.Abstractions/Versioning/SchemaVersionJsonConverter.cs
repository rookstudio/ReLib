using System.Text.Json;
using System.Text.Json.Serialization;

namespace ReLib.Meta.Abstractions.Versioning;

/// <summary>
/// Reads and writes <see cref="SchemaVersion"/> as a plain JSON number.
///
/// <para>Without it the type does not survive a round-trip: <see cref="SchemaVersion.Value"/> has
/// no setter, so System.Text.Json constructs the struct through its implicit parameterless
/// constructor and then silently drops the property — turning a persisted
/// <c>formatVersion: 1</c> back into <c>SchemaVersion(0)</c>, a value the constructor itself
/// rejects. Anything that persists a <see cref="Components.MetaComponent"/> (the metadata disk
/// cache, a launcher's instance file) depends on this.</para>
/// </summary>
internal sealed class SchemaVersionJsonConverter : JsonConverter<SchemaVersion>
{
    /// <inheritdoc/>
    public override SchemaVersion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        // Accept the object form too, so caches written before this converter existed still load.
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            var value = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                var name = reader.GetString();
                if (!reader.Read()) break;
                if (string.Equals(name, nameof(SchemaVersion.Value), StringComparison.OrdinalIgnoreCase)
                    && reader.TokenType == JsonTokenType.Number)
                {
                    value = reader.GetInt32();
                }
            }

            return value >= 1 ? new SchemaVersion(value) : Fallback();
        }

        if (reader.TokenType == JsonTokenType.Number)
        {
            var value = reader.GetInt32();
            return value >= 1 ? new SchemaVersion(value) : Fallback();
        }

        throw new JsonException($"Expected a number for {nameof(SchemaVersion)}, got {reader.TokenType}.");
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, SchemaVersion value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value.Value);
    }

    // A stored 0 is what the pre-converter object form degraded to. The constructor forbids it,
    // and the only schema version any source has ever published is 1.
    private static SchemaVersion Fallback() => new(1);
}
