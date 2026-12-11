using System.Text.Json;
using OccamMcp.Core.Extract;

namespace OccamMcp.Core.Playbooks;

/// <summary>
/// SI-13: a pure, network-free validator for a playbook / genome JSON against the 1.x schema. Given a
/// draft (from the heal loop, a community contributor, or CI vetting a genome file) it returns a graded
/// list of issues — errors that would break <c>resolve</c>/<c>save</c> schema acceptance, warnings that
/// degrade quality, and info nudges — so an agent can fix a recipe before paying for a live verify.
/// Hard errors share <see cref="PlaybookSchemaGate"/> with save (EF-015). It only reads the document;
/// it never fetches. Grade: <c>ready</c> (clean), <c>usable</c> (works, has warnings), <c>broken</c>
/// (has errors).
/// </summary>
public static class PlaybookLinter
{
    public static PlaybookLintReport Lint(string? playbookJson)
    {
        var issues = new List<PlaybookLintIssue>();
        issues.AddRange(PlaybookSchemaGate.CollectHardErrors(playbookJson));

        // Soft checks only when JSON is an object (hard errors already cover empty/invalid JSON).
        if (!string.IsNullOrWhiteSpace(playbookJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(playbookJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    CheckHostsShape(doc.RootElement, issues);
                    CheckRouting(doc.RootElement, issues);
                    CheckContentSelectorBlanks(doc.RootElement, issues);
                    CheckKnowledgeSchema(doc.RootElement, issues);
                    CheckPagination(doc.RootElement, issues);
                    CheckAssertions(doc.RootElement, issues);
                    CheckMetaAndNotes(doc.RootElement, issues);
                }
            }
            catch (JsonException)
            {
                // Hard error already recorded.
            }
        }

        return Report(issues);
    }

    private static void CheckHostsShape(JsonElement root, List<PlaybookLintIssue> issues)
    {
        if (!root.TryGetProperty("hosts", out var hosts) || hosts.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var h in hosts.EnumerateArray())
        {
            var value = h.ValueKind == JsonValueKind.String ? h.GetString() : null;
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (value.Contains("://", StringComparison.Ordinal) || value.Contains('/')
                || value.Any(char.IsWhiteSpace) || value.Any(char.IsUpper))
            {
                issues.Add(Warning("hosts", "host_not_bare",
                    $"host \"{value}\" should be a bare lowercase hostname (no scheme, path, or caps)."));
            }
        }
    }

    private static void CheckContentSelectorBlanks(JsonElement root, List<PlaybookLintIssue> issues)
    {
        if (!PlaybookSchemaGate.TryGetContentSelectors(root, out var selectors))
        {
            return;
        }

        foreach (var s in selectors.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(s.GetString()))
            {
                issues.Add(Warning("extract.contentSelectors", "selector_blank",
                    "contentSelectors contains a blank/non-string entry; it will be ignored."));
            }
        }
    }

    private static void CheckRouting(JsonElement root, List<PlaybookLintIssue> issues)
    {
        if (!root.TryGetProperty("routing", out var routing) || routing.ValueKind != JsonValueKind.Object
            || !routing.TryGetProperty("preferred_backend", out var backendEl))
        {
            return; // routing is optional; resolve defaults to http_then_browser
        }

        var backend = backendEl.ValueKind == JsonValueKind.String ? backendEl.GetString() : null;
        if (!PlaybookSchemaGate.IsKnownBackend(backend))
        {
            issues.Add(Warning("routing.preferred_backend", "invalid_backend",
                $"preferred_backend \"{backend}\" is not http | browser | http_then_browser (or http-then-browser); it will fall back to http_then_browser."));
        }
    }

    private static void CheckKnowledgeSchema(JsonElement root, List<PlaybookLintIssue> issues)
    {
        if (!root.TryGetProperty("knowledge_schema", out var schema) || schema.ValueKind != JsonValueKind.Object)
        {
            return; // optional
        }

        var pageClasses = new HashSet<string>(StringComparer.Ordinal);
        if (root.TryGetProperty("genome", out var genome)
            && genome.TryGetProperty("page_classes", out var pc)
            && pc.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in pc.EnumerateObject())
            {
                pageClasses.Add(p.Name);
            }
        }

        foreach (var entry in schema.EnumerateObject())
        {
            CheckSchemaClassFields(entry, issues);

            if (entry.Name == "default" || pageClasses.Contains(entry.Name))
            {
                continue;
            }

            issues.Add(Warning($"knowledge_schema.{entry.Name}", "unrouted_class",
                $"knowledge_schema class \"{entry.Name}\" has no genome.page_classes route; it will never fire (add a page_classes pattern or rename to \"default\")."));
        }
    }

    private static void CheckPagination(JsonElement root, List<PlaybookLintIssue> issues)
    {
        if (!root.TryGetProperty("pagination", out var pagination))
        {
            return; // optional; transcode falls back to link/a rel=next
        }

        if (pagination.ValueKind != JsonValueKind.Object
            || !pagination.TryGetProperty("next", out var next) || next.ValueKind != JsonValueKind.Object)
        {
            issues.Add(Error("pagination", "pagination_invalid", "pagination must be { \"next\": { selector, attr?, path?, param? } }."));
            return;
        }

        if (string.IsNullOrWhiteSpace(GetString(next, "selector")))
        {
            issues.Add(Error("pagination.next.selector", "missing", "pagination.next needs a selector."));
        }

        CheckFieldSpec("pagination.next", next, requirePath: false, issues);
        if (next.TryGetProperty("param", out var param) && param.ValueKind != JsonValueKind.String)
        {
            issues.Add(Error("pagination.next.param", "pagination_invalid", "param must be a query parameter name (string)."));
        }
    }

    private static readonly HashSet<string> AllowedAssertionKeys = new(StringComparer.Ordinal)
    {
        "records_min", "unit_from", "range_from", "total_from", "empty_result", "page_classes",
    };

    private static void CheckAssertions(JsonElement root, List<PlaybookLintIssue> issues)
    {
        var classCount = 0;
        var allRecordFields = new HashSet<string>(StringComparer.Ordinal);
        if (root.TryGetProperty("knowledge_schema", out var ks) && ks.ValueKind == JsonValueKind.Object)
        {
            foreach (var cls in ks.EnumerateObject())
            {
                if (cls.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                classCount++;
                var classFields = CollectRecordFields(cls.Value);
                foreach (var f in classFields)
                {
                    allRecordFields.Add(f);
                }

                if (cls.Value.TryGetProperty(FieldSpecParser.AssertionsKey, out var classAssertions))
                {
                    ValidateAssertionsObject($"knowledge_schema.{cls.Name}.assertions", classAssertions, classFields, allowPageClasses: false, issues);
                }
            }
        }

        if (!root.TryGetProperty(FieldSpecParser.AssertionsKey, out var rootAssertions))
        {
            return;
        }

        if (rootAssertions.ValueKind == JsonValueKind.Object && classCount > 1)
        {
            var hasScope = rootAssertions.TryGetProperty("page_classes", out var pc)
                && pc.ValueKind == JsonValueKind.Array
                && pc.GetArrayLength() > 0;
            if (!hasScope)
            {
                issues.Add(Error("assertions.page_classes", "assertion_scope_ambiguous",
                    "Root assertions with multiple knowledge_schema page classes must declare page_classes (or move assertions under the target page class)."));
            }
        }

        ValidateAssertionsObject("assertions", rootAssertions, allRecordFields, allowPageClasses: true, issues);
    }

    private static HashSet<string> CollectRecordFields(JsonElement classObj)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        var holder = classObj.TryGetProperty("fields", out var fObj) && fObj.ValueKind == JsonValueKind.Object
            ? fObj
            : classObj;
        if (holder.TryGetProperty("records", out var rec) && rec.ValueKind == JsonValueKind.Object
            && rec.TryGetProperty("fields", out var rf) && rf.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in rf.EnumerateObject())
            {
                fields.Add(field.Name);
            }
        }
        return fields;
    }

    private static void ValidateAssertionsObject(
        string prefix,
        JsonElement assertions,
        HashSet<string> recordFields,
        bool allowPageClasses,
        List<PlaybookLintIssue> issues)
    {
        if (assertions.ValueKind != JsonValueKind.Object)
        {
            issues.Add(Error(prefix, "assertion_invalid", "assertions must be a JSON object."));
            return;
        }

        foreach (var entry in assertions.EnumerateObject())
        {
            if (!AllowedAssertionKeys.Contains(entry.Name) || (entry.Name == "page_classes" && !allowPageClasses))
            {
                issues.Add(Error($"{prefix}.{entry.Name}", "assertion_unknown_key", $"Unknown assertion key \"{entry.Name}\"."));
                continue;
            }

            if (entry.Name == "page_classes")
            {
                if (entry.Value.ValueKind != JsonValueKind.Array
                    || entry.Value.GetArrayLength() == 0
                    || entry.Value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(e.GetString())))
                {
                    issues.Add(Error($"{prefix}.page_classes", "assertion_invalid", "page_classes must be a non-empty array of page class names."));
                }
                continue;
            }

            if (entry.Name == "records_min")
            {
                if (entry.Value.ValueKind != JsonValueKind.Number)
                {
                    issues.Add(Error($"{prefix}.records_min", "assertion_invalid", "records_min must be a number."));
                }
                continue;
            }

            if (entry.Value.ValueKind != JsonValueKind.Object)
            {
                issues.Add(Error($"{prefix}.{entry.Name}", "assertion_invalid", $"{entry.Name} must be an object."));
                continue;
            }

            if (entry.Name is "unit_from" or "range_from")
            {
                var field = GetString(entry.Value, "field");
                if (string.IsNullOrWhiteSpace(field) || (recordFields.Count > 0 && !recordFields.Contains(field)))
                {
                    issues.Add(Error($"{prefix}.{entry.Name}.field", "assertion_field_missing",
                        $"Assertion field \"{field}\" is not declared in records.fields."));
                }
            }

            if (entry.Name == "range_from")
            {
                if (string.IsNullOrWhiteSpace(GetString(entry.Value, "min_path"))
                    || string.IsNullOrWhiteSpace(GetString(entry.Value, "max_path")))
                {
                    issues.Add(Error($"{prefix}.range_from", "assertion_range_paths_missing",
                        "range_from requires both min_path and max_path."));
                }
            }
        }
    }

    private static void CheckSchemaClassFields(JsonProperty schemaClass, List<PlaybookLintIssue> issues)
    {
        var prefix = $"knowledge_schema.{schemaClass.Name}";
        if (schemaClass.Value.ValueKind != JsonValueKind.Object || !schemaClass.Value.EnumerateObject().Any())
        {
            return;
        }

        var before = issues.Count(i => i.Severity == "error");
        foreach (var field in schemaClass.Value.EnumerateObject())
        {
            if (field.Name == FieldSpecParser.AssertionsKey)
            {
                continue;
            }

            if (field.Name != FieldSpecParser.RecordsKey)
            {
                CheckFieldSpec($"{prefix}.{field.Name}", field.Value, requirePath: false, issues);
                continue;
            }

            var records = field.Value;
            if (records.ValueKind != JsonValueKind.Object
                || !records.TryGetProperty("source", out var source) || source.ValueKind != JsonValueKind.Object
                || !records.TryGetProperty("fields", out var recordFields) || recordFields.ValueKind != JsonValueKind.Object)
            {
                issues.Add(Error($"{prefix}.records", "records_reserved",
                    "\"records\" is reserved for a repeated block { source, key, fields }; rename the scalar field."));
                continue;
            }

            var jsonSource = !source.TryGetProperty("base_selector", out _) && !source.TryGetProperty("baseSelector", out _);
            if (jsonSource)
            {
                CheckFieldSpec($"{prefix}.records.source", source, requirePath: true, issues);
            }

            if (string.IsNullOrWhiteSpace(GetString(records, "key")))
            {
                issues.Add(Warning($"{prefix}.records.key", "records_key_missing",
                    "records has no key; duplicates within a page and across crawl pages cannot be removed."));
            }

            foreach (var rf in recordFields.EnumerateObject())
            {
                CheckFieldSpec($"{prefix}.records.fields.{rf.Name}", rf.Value, requirePath: jsonSource, issues);
            }
        }

        if (issues.Count(i => i.Severity == "error") > before)
        {
            return;
        }

        try
        {
            _ = FieldSpecParser.ParseFromSchemaFields(schemaClass.Value);
        }
        catch (ArgumentException ex)
        {
            issues.Add(Error(prefix, "knowledge_schema_invalid", ex.Message));
        }
    }

    private static void CheckFieldSpec(string field, JsonElement spec, bool requirePath, List<PlaybookLintIssue> issues)
    {
        if (spec.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var path = GetString(spec, "path");
        if (path is null && (requirePath || GetString(spec, "attr") == "json"))
        {
            issues.Add(Error(field, "json_path_missing", "attr=\"json\" (and every JSON record field) needs a path."));
        }
        else if (path is not null && !JsonPathGrammar.TryValidate(path, out var pathError))
        {
            issues.Add(Warning(field, "json_path_invalid",
                $"path \"{path}\" violates the closed grammar (dot keys, [N], [*], [key=value]): {pathError}. It will resolve to null."));
        }

        if (!spec.TryGetProperty("transforms", out var transforms))
        {
            return;
        }

        if (transforms.ValueKind != JsonValueKind.Array)
        {
            issues.Add(Error(field, "transform_invalid", "transforms must be an array of strings."));
            return;
        }

        foreach (var t in transforms.EnumerateArray())
        {
            var value = t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (!FieldTransformVocabulary.TryValidate(value, out var error))
            {
                issues.Add(Error(field, "transform_invalid", $"{error}."));
            }
        }
    }

    private static void CheckMetaAndNotes(JsonElement root, List<PlaybookLintIssue> issues)
    {
        var hasTitle = root.TryGetProperty("meta", out var meta)
            && meta.ValueKind == JsonValueKind.Object
            && !string.IsNullOrWhiteSpace(GetString(meta, "title"));
        if (!hasTitle)
        {
            issues.Add(Warning("meta.title", "missing", "meta.title helps operators identify the recipe."));
        }

        if (string.IsNullOrWhiteSpace(GetString(root, "agent_notes")))
        {
            issues.Add(Info("agent_notes", "missing",
                "agent_notes guides the consuming model (hub-vs-leaf, focus_query hints); recommended."));
        }
    }

    private static PlaybookLintReport Report(List<PlaybookLintIssue> issues)
    {
        var errors = issues.Count(i => i.Severity == "error");
        var warnings = issues.Count(i => i.Severity == "warning");
        var infos = issues.Count(i => i.Severity == "info");
        var grade = errors > 0 ? "broken" : warnings > 0 ? "usable" : "ready";
        return new PlaybookLintReport(grade, errors == 0, errors, warnings, infos, [.. issues]);
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static PlaybookLintIssue Error(string field, string code, string message) => new("error", field, code, message);
    private static PlaybookLintIssue Warning(string field, string code, string message) => new("warning", field, code, message);
    private static PlaybookLintIssue Info(string field, string code, string message) => new("info", field, code, message);
}

public sealed record PlaybookLintIssue(string Severity, string Field, string Code, string Message);

/// <summary>
/// Lint outcome. <see cref="Grade"/> ∈ ready | usable | broken; <see cref="AgentReady"/> is true iff
/// there are no hard errors (i.e. save would accept the schema/hygiene gate — live verify is separate).
/// </summary>
public sealed record PlaybookLintReport(
    string Grade,
    bool AgentReady,
    int Errors,
    int Warnings,
    int Infos,
    PlaybookLintIssue[] Issues);
