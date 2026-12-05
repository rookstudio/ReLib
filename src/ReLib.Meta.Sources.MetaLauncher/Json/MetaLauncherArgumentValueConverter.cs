namespace ReLib.Meta.Sources.MetaLauncher.Json;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Converts meta-launcher argument value which can be a plain string or an object with rules+value.
/// </summary>
internal sealed class MetaLauncherArgumentValueConverter : JsonConverter<List<string>>
{
    public override List<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return [reader.GetString()!];
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            var values = new List<string>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray) break;
                if (reader.TokenType == JsonTokenType.String)
                    values.Add(reader.GetString()!);
            }
            return values;
        }

        // Object with rules — skip for now, rules handled separately
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            return [];
        }

        return [];
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value, options);
    }
}
