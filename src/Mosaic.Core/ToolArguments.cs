using System.Text.Json;

namespace Mosaic.Core;

/// <summary>
/// Checks a call's arguments against the tool's input schema. It covers the part of JSON Schema that tool inputs use:
/// type, required, properties, additionalProperties (false), items and enum. Other keywords are not enforced.
/// </summary>
internal static class ToolArguments
{
    public static void Validate(string toolName, JsonElement? schema, JsonElement arguments)
    {
        if (schema is { } rules && Problem(rules, arguments, "arguments") is { } problem)
        {
            throw new WorkflowRejectedException($"Tool '{toolName}': {problem}");
        }
    }

    private static string? Problem(JsonElement schema, JsonElement value, string where)
    {
        if (schema.ValueKind != JsonValueKind.Object) return null;
        if (schema.TryGetProperty("type", out var type) && !MatchesType(type, value)) return $"{where} must be {type.GetRawText()}.";
        if (schema.TryGetProperty("enum", out var allowed) && allowed.ValueKind == JsonValueKind.Array &&
            !allowed.EnumerateArray().Any(option => JsonElement.DeepEquals(option, value))) return $"{where} must be one of {allowed.GetRawText()}.";
        return value.ValueKind switch
        {
            JsonValueKind.Object => ObjectProblem(schema, value, where),
            JsonValueKind.Array when schema.TryGetProperty("items", out var items) =>
                value.EnumerateArray().Select((item, index) => Problem(items, item, $"{where}[{index}]")).FirstOrDefault(problem => problem is not null),
            _ => null
        };
    }

    private static string? ObjectProblem(JsonElement schema, JsonElement value, string where)
    {
        if (schema.TryGetProperty("required", out var required) && required.ValueKind == JsonValueKind.Array)
        {
            foreach (var name in required.EnumerateArray())
            {
                if (name.ValueKind == JsonValueKind.String && !value.TryGetProperty(name.GetString()!, out _)) return $"{where}.{name.GetString()} is required.";
            }
        }

        var known = schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object ? properties : (JsonElement?)null;
        var closed = schema.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind == JsonValueKind.False;
        foreach (var property in value.EnumerateObject())
        {
            if (known is { } declared && declared.TryGetProperty(property.Name, out var rules))
            {
                if (Problem(rules, property.Value, $"{where}.{property.Name}") is { } problem) return problem;
            }
            else if (closed)
            {
                return $"{where}.{property.Name} is not known.";
            }
        }
        return null;
    }

    private static bool MatchesType(JsonElement type, JsonElement value) => type.ValueKind switch
    {
        JsonValueKind.String => IsType(type.GetString()!, value),
        JsonValueKind.Array => type.EnumerateArray().Any(option => option.ValueKind == JsonValueKind.String && IsType(option.GetString()!, value)),
        _ => true
    };

    private static bool IsType(string type, JsonElement value) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) && decimal.Truncate(number) == number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => true
    };
}
