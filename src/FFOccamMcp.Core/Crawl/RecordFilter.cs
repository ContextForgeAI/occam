using System.Text.Json;

namespace OccamMcp.Core.Crawl;

/// <summary>
/// Per-field filter predicate for <c>occam_crawl(output=records, filters=...)</c>.
/// Numeric ops: lt, lte, gt, gte, eq. String ops: eq, contains.
/// Per-field boolean <c>or_null</c> (default false) retains records where the field is null or missing.
/// </summary>
public sealed class RecordFilterSet
{
    public IReadOnlyList<FieldFilter> Fields { get; }

    private RecordFilterSet(IReadOnlyList<FieldFilter> fields) => Fields = fields;

    public static bool TryParse(string? json, out RecordFilterSet? filterSet, out string? error)
    {
        filterSet = null;
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "filters must be a JSON object mapping field names to condition objects.";
                return false;
            }

            var fields = new List<FieldFilter>();
            foreach (var fieldProp in doc.RootElement.EnumerateObject())
            {
                if (fieldProp.Value.ValueKind != JsonValueKind.Object)
                {
                    error = $"filters.{fieldProp.Name} must be an object of operator conditions.";
                    return false;
                }

                var orNull = false;
                var conditions = new List<FilterCondition>();
                foreach (var opProp in fieldProp.Value.EnumerateObject())
                {
                    var op = opProp.Name;
                    if (op == "or_null")
                    {
                        if (opProp.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        {
                            error = $"filters.{fieldProp.Name}.or_null must be a boolean.";
                            return false;
                        }

                        orNull = opProp.Value.GetBoolean();
                        continue;
                    }

                    switch (op)
                    {
                        case "lt":
                        case "lte":
                        case "gt":
                        case "gte":
                            if (opProp.Value.ValueKind != JsonValueKind.Number || !opProp.Value.TryGetDouble(out var num))
                            {
                                error = $"filters.{fieldProp.Name}.{op} requires a JSON number.";
                                return false;
                            }

                            conditions.Add(new FilterCondition(op, num, null));
                            break;

                        case "contains":
                            if (opProp.Value.ValueKind != JsonValueKind.String)
                            {
                                error = $"filters.{fieldProp.Name}.contains requires a JSON string.";
                                return false;
                            }

                            conditions.Add(new FilterCondition(op, null, opProp.Value.GetString() ?? ""));
                            break;

                        case "eq":
                            if (opProp.Value.ValueKind == JsonValueKind.Number && opProp.Value.TryGetDouble(out var eqNum))
                            {
                                conditions.Add(new FilterCondition(op, eqNum, null));
                            }
                            else if (opProp.Value.ValueKind == JsonValueKind.String)
                            {
                                conditions.Add(new FilterCondition(op, null, opProp.Value.GetString() ?? ""));
                            }
                            else
                            {
                                error = $"filters.{fieldProp.Name}.eq requires a JSON number or string.";
                                return false;
                            }

                            break;

                        default:
                            error = $"Unknown filter operator \"{op}\" on field \"{fieldProp.Name}\". Allowed: lt, lte, gt, gte, eq, contains, or_null.";
                            return false;
                    }
                }

                if (conditions.Count == 0)
                {
                    error = $"filters.{fieldProp.Name} must specify at least one operator.";
                    return false;
                }

                fields.Add(new FieldFilter(fieldProp.Name, orNull, conditions));
            }

            filterSet = new RecordFilterSet(fields);
            return true;
        }
        catch (JsonException ex)
        {
            error = $"Invalid filters JSON: {ex.Message}";
            return false;
        }
    }

    public bool ValidateFields(IReadOnlySet<string> knownFields, out string? error)
    {
        error = null;
        if (knownFields.Count == 0)
        {
            return true;
        }

        foreach (var field in Fields)
        {
            if (!knownFields.Contains(field.Name))
            {
                error = $"Unknown filter field \"{field.Name}\". Available fields: {string.Join(", ", knownFields.OrderBy(x => x, StringComparer.Ordinal))}.";
                return false;
            }
        }

        return true;
    }

    public bool Matches(JsonElement record)
    {
        if (record.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (var field in Fields)
        {
            if (!record.TryGetProperty(field.Name, out var val) || val.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                if (field.OrNull)
                {
                    continue;
                }

                return false;
            }

            foreach (var cond in field.Conditions)
            {
                if (!MatchesCondition(val, cond))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool MatchesCondition(JsonElement val, FilterCondition cond)
    {
        if (cond.NumberValue is { } targetNum)
        {
            if (val.ValueKind != JsonValueKind.Number || !val.TryGetDouble(out var actual))
            {
                return false;
            }

            return cond.Op switch
            {
                "lt" => actual < targetNum,
                "lte" => actual <= targetNum,
                "gt" => actual > targetNum,
                "gte" => actual >= targetNum,
                "eq" => actual == targetNum,
                _ => false,
            };
        }

        if (cond.StringValue is { } targetStr)
        {
            if (val.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var actualStr = val.GetString() ?? "";
            return cond.Op switch
            {
                "eq" => string.Equals(actualStr, targetStr, StringComparison.OrdinalIgnoreCase),
                "contains" => actualStr.Contains(targetStr, StringComparison.OrdinalIgnoreCase),
                _ => false,
            };
        }

        return false;
    }
}

public sealed record FieldFilter(string Name, bool OrNull, IReadOnlyList<FilterCondition> Conditions);

public sealed record FilterCondition(string Op, double? NumberValue, string? StringValue);
