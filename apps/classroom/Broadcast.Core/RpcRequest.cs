using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Broadcast.Core.RelayText;

namespace Broadcast.Core;

public sealed class RpcRequest
{
    private readonly RequestShape _arguments;
    internal RequestShape Arguments => _arguments;

    internal RpcRequest(string name, string description, RequestShape arguments, string? variant = null)
    {
        Name = name;
        Description = description;
        _arguments = arguments;
        Label = variant is null ? name : $"{name} · {variant}";
    }

    public string Name { get; }
    public string Label { get; }
    public string Description { get; }

    public string Example() => _arguments.Example()!.ToJsonString(Json.Options);

    public string Schema()
    {
        var schema = _arguments.Schema();
        schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
        schema["title"] = Label;
        return schema.ToJsonString(Json.Options);
    }

    public JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        _arguments.Validate(document.RootElement, Name);
        return document.RootElement.Clone();
    }

    public override string ToString() => Label;
}

internal sealed record RequestField(string Name, RequestShape Shape, bool Optional = false, bool IncludeExample = false);

internal sealed record RequestShape(string Type, Func<JsonNode?> Sample, string? Format = null,
    bool Nullable = false, int? Minimum = null, int? Maximum = null, object[]? Values = null,
    RequestShape? Items = null, int? MinItems = null, int? MaxItems = null, RequestField[]? Fields = null)
{
    public JsonNode? Example()
    {
        if (Fields is null) return Sample();
        var example = new JsonObject();
        foreach (var field in Fields.Where(field => !field.Optional || field.IncludeExample))
            example[field.Name] = field.Shape.Nullable && !field.IncludeExample ? null : field.Shape.Example();
        return example;
    }

    public JsonObject Schema()
    {
        var schema = new JsonObject { ["type"] = Nullable ? new JsonArray(Type, "null") : JsonValue.Create(Type) };
        if (Format is not null) schema["format"] = Format;
        if (Minimum is int min) schema["minimum"] = min;
        if (Maximum is int max) schema["maximum"] = max;
        if (Values is not null) schema["enum"] = JsonSerializer.SerializeToNode(Values);
        if (MinItems is int minItems) schema["minItems"] = minItems;
        if (MaxItems is int maxItems) schema["maxItems"] = maxItems;
        if (Items is not null) schema["items"] = Items.Schema();
        if (Fields is not null)
        {
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var field in Fields)
            {
                properties[field.Name] = field.Shape.Schema();
                if (!field.Optional) required.Add(field.Name);
            }
            schema["properties"] = properties;
            schema["additionalProperties"] = false;
            if (required.Count > 0) schema["required"] = required;
        }
        return schema;
    }

    public void Validate(JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Null && Nullable) return;
        var valid = Type switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false
        };
        if (!valid) throw new FormatException(L("{0} 的类型必须为 {1}。", path, Type));

        if (Values is not null && !Values.Any(option => option switch
        {
            string text => value.GetString() == text,
            int number => value.GetInt32() == number,
            bool flag => value.GetBoolean() == flag,
            _ => false
        }))
            throw new FormatException(L("{0} 必须是架构中列出的值之一。", path));

        if (Type == "integer" && (value.GetInt32() < Minimum || value.GetInt32() > Maximum))
            throw new FormatException(L("{0} 超出架构中的范围。", path));

        if (Format is not null)
        {
            var text = value.GetString()!;
            var matches = Format switch
            {
                "uuid" => Guid.TryParseExact(text, "D", out _),
                "date" => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                "date-time" => text.Length >= 20 && (text.EndsWith('Z') || text[^6] is '+' or '-') &&
                    DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                _ => false
            };
            if (!matches) throw new FormatException(L("{0} 的格式必须为 {1}。", path, Format));
        }

        if (Items is not null)
        {
            if (value.GetArrayLength() < MinItems || value.GetArrayLength() > MaxItems)
                throw new FormatException(L("{0} 的项目数量超出架构中的范围。", path));
            int index = 0;
            foreach (var item in value.EnumerateArray())
                Items.Validate(item, $"{path}[{index++}]");
        }

        if (Fields is not null)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                var propertyPath = path + "." + property.Name;
                if (!seen.Add(property.Name)) throw new FormatException(L("{0} 重复出现。", propertyPath));
                var field = Array.Find(Fields, field => field.Name == property.Name)
                    ?? throw new FormatException(L("{0} 不是此请求的参数。", propertyPath));
                field.Shape.Validate(property.Value, propertyPath);
            }
            foreach (var field in Fields)
                if (!field.Optional && !seen.Contains(field.Name))
                    throw new FormatException(L("缺少参数 {0}。", path + "." + field.Name));
        }
    }
}
