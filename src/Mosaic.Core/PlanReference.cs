using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

namespace Mosaic.Core;

/// <summary>
/// A placeholder in a plan: an earlier step's result, or the current loop item. With <c>path</c>, a JSON Pointer (RFC 6901),
/// it stands for one value inside it.
/// </summary>
internal sealed record PlanReference(string? StepId, string? Path)
{
    private const string Step = "$ref";
    private const string Item = "$item";
    private const string PathName = "path";

    /// <summary>Reads a placeholder. False when the value is ordinary data.</summary>
    public static bool TryRead(JsonElement value, [NotNullWhen(true)] out PlanReference? reference)
    {
        reference = null;
        if (value.ValueKind != JsonValueKind.Object) return false;
        var properties = value.EnumerateObject().ToArray();
        var target = properties.FirstOrDefault(property => property.NameEquals(Step) || property.NameEquals(Item));
        var hasPath = value.TryGetProperty(PathName, out var pathElement);
        if (target.Value.ValueKind == JsonValueKind.Undefined || properties.Length != (hasPath ? 2 : 1)) return false;

        string? path = null;
        if (hasPath)
        {
            path = pathElement.ValueKind == JsonValueKind.String ? pathElement.GetString()! : throw new WorkflowRejectedException("A path must be a string.");
            if (path.Length > 0 && path[0] != '/') throw new WorkflowRejectedException("A path must be empty or start with '/', for example \"/id\".");
        }
        if (target.NameEquals(Item))
        {
            if (target.Value.ValueKind != JsonValueKind.True) throw new WorkflowRejectedException("$item is only valid as true inside a forEach argument template.");
            reference = new PlanReference(null, path);
            return true;
        }
        if (target.Value.ValueKind != JsonValueKind.String) throw new WorkflowRejectedException("References must point to results from earlier steps.");
        reference = new PlanReference(target.Value.GetString(), path);
        return true;
    }

    /// <summary>Follows the path into the value this placeholder stands for.</summary>
    public JsonElement Select(JsonElement value)
    {
        if (string.IsNullOrEmpty(Path)) return value;
        foreach (var part in Path[1..].Split('/'))
        {
            var name = part.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            var found = value.ValueKind switch
            {
                JsonValueKind.Object => value.TryGetProperty(name, out var property) ? property : (JsonElement?)null,
                JsonValueKind.Array => IsIndex(name) && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var index) && index < value.GetArrayLength() ? value[index] : null,
                _ => null
            };
            value = found ?? throw new WorkflowRejectedException($"There is nothing at path '{Path}'.");
        }
        return value;
    }

    private static bool IsIndex(string name) => name.Length > 0 && (name == "0" || name[0] != '0');
}
