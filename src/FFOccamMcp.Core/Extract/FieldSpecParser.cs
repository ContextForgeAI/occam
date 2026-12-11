using System.Text.Json;

namespace OccamMcp.Core.Extract;

public static class FieldSpecParser
{
    /// <summary>Reserved page-class key for the repeated block (owner decision: no <c>$</c> prefix).</summary>
    public const string RecordsKey = "records";

    /// <summary>Reserved page-class key for self-verification assertions (WP9 / R2).</summary>
    public const string AssertionsKey = "assertions";

    private enum FieldContext
    {
        Scalar,
        JsonRecord,
        CssRecord,
    }

    public static FieldExtractionPlan Parse(string fieldsJson)
    {
        if (string.IsNullOrWhiteSpace(fieldsJson))
        {
            throw new ArgumentException("fields JSON is required.");
        }

        using var doc = JsonDocument.Parse(fieldsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("fields must be a JSON object.");
        }

        return ParseObject(doc.RootElement, "fields object is empty.");
    }

    public static FieldExtractionPlan ParseFromSchemaFields(JsonElement schemaFields)
    {
        if (schemaFields.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("schema fields must be a JSON object.");
        }

        return ParseObject(schemaFields, "schema fields object is empty.");
    }

    private static FieldExtractionPlan ParseObject(JsonElement root, string emptyMessage)
    {
        var fields = new Dictionary<string, FieldSpec>(StringComparer.Ordinal);
        RecordsSpec? records = null;
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name == RecordsKey)
            {
                records = ParseRecords(property.Value);
                continue;
            }

            if (property.Name == AssertionsKey)
            {
                continue;
            }

            fields[property.Name] = ParseSpec(property.Name, property.Value, FieldContext.Scalar);
        }

        if (fields.Count == 0 && records is null)
        {
            throw new ArgumentException(emptyMessage);
        }

        return new FieldExtractionPlan { Fields = fields, Records = records };
    }

    private static RecordsSpec ParseRecords(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object
            || !node.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.Object
            || !node.TryGetProperty("fields", out var fieldsNode) || fieldsNode.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException(
                "\"records\" is reserved for a repeated block and needs { source, fields } — do not use it as a scalar field name.");
        }

        var baseSelector = ReadString(source, "base_selector") ?? ReadString(source, "baseSelector");
        string? sourceSelector = null;
        string? sourcePath = null;
        if (baseSelector is null)
        {
            sourceSelector = ReadString(source, "selector");
            sourcePath = ReadString(source, "path");
            if (sourceSelector is null || sourcePath is null || ReadString(source, "attr") != "json")
            {
                throw new ArgumentException(
                    "records.source needs either base_selector (CSS rows) or selector + attr=\"json\" + path (JSON array).");
            }
        }

        var context = baseSelector is null ? FieldContext.JsonRecord : FieldContext.CssRecord;
        var fields = new Dictionary<string, FieldSpec>(StringComparer.Ordinal);
        foreach (var property in fieldsNode.EnumerateObject())
        {
            fields[property.Name] = ParseSpec(property.Name, property.Value, context);
        }

        if (fields.Count == 0)
        {
            throw new ArgumentException("records.fields is empty.");
        }

        var key = ReadString(node, "key");
        if (key is not null && !fields.ContainsKey(key))
        {
            throw new ArgumentException($"records.key \"{key}\" is not one of records.fields.");
        }

        return new RecordsSpec
        {
            SourceSelector = sourceSelector,
            SourcePath = sourcePath,
            BaseSelector = baseSelector,
            Key = key,
            Fields = fields,
        };
    }

    private static FieldSpec ParseSpec(string name, JsonElement node, FieldContext context)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"Field \"{name}\" must be an object.");
        }

        var selector = ReadString(node, "selector") ?? string.Empty;
        var attr = ReadString(node, "attr") ?? "text";
        var path = ReadString(node, "path");

        switch (context)
        {
            case FieldContext.Scalar when selector.Length == 0:
                throw new ArgumentException("Each field requires a non-empty selector.");
            case FieldContext.Scalar when attr == "json" && path is null:
                throw new ArgumentException($"Field \"{name}\": attr=\"json\" requires a path.");
            case FieldContext.JsonRecord when path is null:
                throw new ArgumentException($"records field \"{name}\" requires a path relative to the record.");
        }

        var multiple = node.TryGetProperty("multiple", out var multipleNode)
            && multipleNode.ValueKind is JsonValueKind.True or JsonValueKind.False
            && multipleNode.GetBoolean();
        int? divide = node.TryGetProperty("divide", out var divideNode) && divideNode.TryGetInt32(out var d) ? d : null;

        return new FieldSpec
        {
            Selector = selector,
            Attribute = attr,
            Multiple = multiple,
            Divide = divide,
            Path = path,
            Transforms = ParseTransforms(name, node),
            Unit = ReadString(node, "unit"),
        };
    }

    private static IReadOnlyList<string>? ParseTransforms(string name, JsonElement node)
    {
        if (!node.TryGetProperty("transforms", out var list))
        {
            return null;
        }

        if (list.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException($"Field \"{name}\": transforms must be an array of strings.");
        }

        var result = new List<string>();
        foreach (var item in list.EnumerateArray())
        {
            var spec = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (!FieldTransformVocabulary.TryValidate(spec, out var error))
            {
                throw new ArgumentException($"Field \"{name}\": {error}.");
            }

            result.Add(spec!.Trim());
        }

        return result;
    }

    private static string? ReadString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString())
            ? el.GetString()
            : null;
}
