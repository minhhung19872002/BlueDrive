using System.Text.Json;
using System.Text.Json.Nodes;

namespace BlueDrive.Application.Features.Pages;

/// <summary>
/// The subset of JSON Schema the web part manifests use (type, properties, required, additionalProperties: false, enum, maxLength, minimum,
/// maximum, items, minItems, maxItems, format uuid). Errors are paths with a Vietnamese reason; an empty list means valid.
/// </summary>
public static class JsonSchemaLite
{
    public static List<string> Validate(JsonNode? schema, JsonNode? value, string path = "$")
    {
        var errors = new List<string>();
        Check(schema?.AsObject(), value, path, errors);
        return errors;
    }

    private static void Check(JsonObject? s, JsonNode? v, string path, List<string> errors)
    {
        if (s is null) return;
        var type = s["type"]?.GetValue<string>();
        if (v is null)
        {
            if (type != "null") errors.Add($"{path}: thiếu giá trị");
            return;
        }
        switch (type)
        {
            case "object":
                if (v is not JsonObject o) { errors.Add($"{path}: phải là đối tượng"); return; }
                var props = s["properties"]?.AsObject();
                foreach (var req in s["required"]?.AsArray() ?? [])
                    if (!o.ContainsKey(req!.GetValue<string>())) errors.Add($"{path}.{req}: bắt buộc");
                foreach (var (k, child) in o)
                {
                    if (props?[k] is JsonObject ps) Check(ps, child, $"{path}.{k}", errors);
                    else if (s["additionalProperties"]?.GetValue<bool>() == false) errors.Add($"{path}.{k}: thuộc tính không được hỗ trợ");
                }
                break;
            case "array":
                if (v is not JsonArray a) { errors.Add($"{path}: phải là mảng"); return; }
                if (s["maxItems"] is { } maxNode && (int)Num(maxNode) is var max && a.Count > max) errors.Add($"{path}: tối đa {max} phần tử");
                if (s["minItems"] is { } minNode && (int)Num(minNode) is var min && a.Count < min) errors.Add($"{path}: tối thiểu {min} phần tử");
                for (var i = 0; i < a.Count; i++) Check(s["items"]?.AsObject(), a[i], $"{path}[{i}]", errors);
                break;
            case "string":
                if (v is not JsonValue sv || sv.GetValueKind() != JsonValueKind.String) { errors.Add($"{path}: phải là chuỗi"); return; }
                var str = sv.GetValue<string>();
                if (s["maxLength"] is { } mlNode && (int)Num(mlNode) is var ml && str.Length > ml) errors.Add($"{path}: dài quá {ml} ký tự");
                if (s["enum"] is JsonArray e && e.All(x => x!.GetValue<string>() != str)) errors.Add($"{path}: giá trị \"{str}\" không hợp lệ");
                if (s["format"]?.GetValue<string>() == "uuid" && !Guid.TryParse(str, out _)) errors.Add($"{path}: phải là mã định danh");
                break;
            case "integer" or "number":
                if (v is not JsonValue nv || nv.GetValueKind() != JsonValueKind.Number) { errors.Add($"{path}: phải là số"); return; }
                var n = Num(nv);
                if (type == "integer" && n != Math.Floor(n)) errors.Add($"{path}: phải là số nguyên");
                if (s["minimum"] is { } loNode && Num(loNode) is var lo && n < lo) errors.Add($"{path}: nhỏ nhất {lo}");
                if (s["maximum"] is { } hiNode && Num(hiNode) is var hi && n > hi) errors.Add($"{path}: lớn nhất {hi}");
                break;
            case "boolean":
                if (v is not JsonValue bv || bv.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) errors.Add($"{path}: phải là Có/Không");
                break;
        }
    }

    /// <summary>A number whatever the CLR type it was built from (int, long, double, or parsed JSON).</summary>
    private static double Num(JsonNode node) => double.Parse(node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ builders (keeps the manifests readable)

    public static JsonObject Obj(params (string Name, JsonObject Schema, bool Required)[] props)
    {
        var p = new JsonObject();
        foreach (var (name, schema, _) in props) p[name] = schema;
        var o = new JsonObject { ["type"] = "object", ["additionalProperties"] = false, ["properties"] = p };
        var req = props.Where(x => x.Required).Select(x => (JsonNode)x.Name).ToArray();
        if (req.Length > 0) o["required"] = new JsonArray(req);
        return o;
    }

    public static JsonObject Str(int maxLength, params string[] values)
    {
        var o = new JsonObject { ["type"] = "string", ["maxLength"] = maxLength };
        if (values.Length > 0) o["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray());
        return o;
    }

    public static JsonObject Id() => new() { ["type"] = "string", ["format"] = "uuid", ["maxLength"] = 36 };

    public static JsonObject Int(int min, int max) => new() { ["type"] = "integer", ["minimum"] = min, ["maximum"] = max };

    public static JsonObject Bool() => new() { ["type"] = "boolean" };

    public static JsonObject Arr(JsonObject items, int maxItems, int minItems = 0) =>
        new() { ["type"] = "array", ["items"] = items, ["maxItems"] = maxItems, ["minItems"] = minItems };
}
