namespace ReLib.Meta.Sources.Upstream.Mojang.Json;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Converts arguments that can be strings or objects with rules.</summary>
internal sealed class PistonArgumentConverter : JsonConverter<PistonArgumentJson>
{
    public override PistonArgumentJson? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new PistonArgumentJson
            {
                Value = [reader.GetString()!],
            };
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;

            var rules = new List<PistonRuleJson>();
            if (root.TryGetProperty("rules", out var rulesEl))
            {
                foreach (var rule in rulesEl.EnumerateArray())
                {
                    rules.Add(JsonSerializer.Deserialize<PistonRuleJson>(rule.GetRawText(), options)!);
                }
            }

            var values = new List<string>();
            if (root.TryGetProperty("value", out var valueEl))
            {
                if (valueEl.ValueKind == JsonValueKind.String)
                {
                    values.Add(valueEl.GetString()!);
                }
                else if (valueEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in valueEl.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                            values.Add(item.GetString()!);
                    }
                }
            }

            return new PistonArgumentJson { Value = values, Rules = rules.Count > 0 ? rules : null };
        }

        return null;
    }

    public override void Write(Utf8JsonWriter writer, PistonArgumentJson value, JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value.Value ?? [], options);
    }
}
