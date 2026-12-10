using System.Text.Json;
using OccamMcp.Core.Extract;
using OccamMcp.Core.Handles;
using OccamMcp.Core.Playbooks;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Session;
using OccamMcp.Core.Workers;

namespace OccamMcp.Core.Services;

public sealed class KnowledgeExtractService(
    PlaybookSeedResolver playbookSeedResolver,
    CssExtractWorker cssExtractWorker,
    WorkerPaths workerPaths,
    SourceHandleStore sourceHandles)
{
    public KnowledgeExtractResult Extract(
        string url,
        OccamBackendPolicy backendPolicy = OccamBackendPolicy.HttpThenBrowser,
        string? sessionProfile = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(url))
        {
            return KnowledgeExtractResult.Failed(url ?? string.Empty, "invalid_arguments", "url is required.");
        }

        if (!sourceHandles.TryBind(url, out var boundUrl, out var bindCode, out var bindMessage))
        {
            return KnowledgeExtractResult.Failed(url.Trim(), bindCode!, bindMessage!);
        }

        url = boundUrl;
        var preflight = FetchPreflight.Prepare(url.Trim(), sessionProfile);
        if (!preflight.Ok)
        {
            return KnowledgeExtractResult.Failed(
                url.Trim(),
                preflight.FailureCode ?? "invalid_arguments",
                preflight.FailureMessage ?? "Invalid URL.");
        }

        var resolved = playbookSeedResolver.ResolveExtended(new PlaybookResolveOptions(url.Trim()));
        if (!resolved.Ok)
        {
            return KnowledgeExtractResult.Failed(
                url.Trim(),
                resolved.FailureCode ?? "playbook_not_found",
                resolved.Message ?? "No playbook for URL.",
                playbookId: resolved.PlaybookId);
        }

        if (string.IsNullOrWhiteSpace(resolved.RawWinningPlaybookJson))
        {
            return KnowledgeExtractResult.Failed(
                url.Trim(),
                "playbook_not_found",
                "No playbook document for URL.",
                playbookId: resolved.PlaybookId);
        }

        var playbookRoot = PlaybookGenomeMerger.ParseRoot(resolved.RawWinningPlaybookJson);
        if (!KnowledgeSchemaPlanner.TryMatch(playbookRoot, url.Trim(), out var schemaMatch, out var schemaFailure))
        {
            return KnowledgeExtractResult.Failed(
                url.Trim(),
                schemaFailure ?? "knowledge_schema_missing",
                FormatSchemaFailureMessage(schemaFailure),
                playbookId: resolved.PlaybookId,
                pageClass: resolved.PageClass);
        }

        FieldExtractionPlan plan;
        try
        {
            plan = FieldSpecParser.ParseFromSchemaFields(schemaMatch!.SchemaFields);
        }
        catch (ArgumentException ex)
        {
            return KnowledgeExtractResult.Failed(
                url.Trim(),
                "invalid_arguments",
                ex.Message,
                playbookId: resolved.PlaybookId,
                pageClass: schemaMatch!.PageClass);
        }

        if (!workerPaths.IsCssExtractConfigured)
        {
            return KnowledgeExtractResult.Failed(
                url.Trim(),
                "workers_unavailable",
                "Occam CSS extract worker is not installed. Run occam doctor.",
                playbookId: resolved.PlaybookId,
                pageClass: schemaMatch.PageClass);
        }

        using (preflight.HeadersScope)
        {
            var headersFile = preflight.ActiveHeadersFile;
            var storageStateFile = preflight.ActiveStorageStatePath;
            var effectivePolicy = ResolveEffectiveBackendPolicy(backendPolicy, resolved.PreferredBackend);
            var browserFallback = effectivePolicy is OccamBackendPolicy.Browser or OccamBackendPolicy.HttpThenBrowser;
            JsonElement? pagination = playbookRoot.ValueKind == JsonValueKind.Object
                && playbookRoot.TryGetProperty("pagination", out var paginationNode)
                && paginationNode.ValueKind == JsonValueKind.Object
                    ? paginationNode
                    : null;
            JsonElement? assertions = ResolveAssertionsForClass(playbookRoot, schemaMatch);

            var extract = cssExtractWorker.Extract(
                url.Trim(),
                plan,
                browserFallback: false,
                headersFile: headersFile,
                storageStateFile: storageStateFile,
                pagination: pagination,
                assertions: assertions);

            if (!extract.Ok
                && browserFallback
                && effectivePolicy == OccamBackendPolicy.HttpThenBrowser
                && ShouldRetryWithBrowser(extract.FailureCode))
            {
                extract = cssExtractWorker.Extract(
                    url.Trim(),
                    plan,
                    browserFallback: true,
                    headersFile: headersFile,
                    storageStateFile: storageStateFile,
                    pagination: pagination,
                    assertions: assertions);
            }

            if (!extract.Ok)
            {
                var code = FailureCodeStrings.Normalize(extract.FailureCode ?? "extraction_failed");
                if (code == "content_extraction_failed")
                {
                    code = "extraction_failed";
                }

                return KnowledgeExtractResult.Failed(
                    url.Trim(),
                    code,
                    FailureCodeStrings.FormatExtractKnowledgeMessage(code, extract.FailureMessage),
                    playbookId: resolved.PlaybookId,
                    pageClass: schemaMatch.PageClass,
                    latencyMs: extract.LatencyMs,
                    partialFacts: code == "playbook_assertion_failed" ? [] : BuildFacts(plan, extract.Data, extract.Raw),
                    failureDetail: extract.FailureDetail);
            }

            var facts = BuildFacts(plan, extract.Data, extract.Raw);
            var records = plan.Records is not null && extract.Records is { ValueKind: JsonValueKind.Array } r
                ? r
                : (JsonElement?)null;
            return new KnowledgeExtractResult
            {
                Ok = true,
                Url = url.Trim(),
                PlaybookId = resolved.PlaybookId ?? string.Empty,
                PageClass = schemaMatch.PageClass,
                Facts = facts,
                Records = records,
                RecordCount = records?.GetArrayLength(),
                RecordKey = records is null ? null : plan.Records!.Key,
                RecordsDeduped = records is null ? null : extract.RecordStats?.Deduped ?? 0,
                RecordSchema = records is null ? null : BuildRecordSchema(plan.Records!),
                Warnings = extract.Warnings is { Length: > 0 } w ? w : null,
                Pagination = extract.Pagination,
                Empty = extract.Empty,
                DeclaredTotal = extract.DeclaredTotal,
                Meta = new KnowledgeExtractMeta(KnowledgeObjectIds.ComputeKoId(url.Trim())),
                LatencyMs = extract.LatencyMs,
                Backend = extract.Backend,
            };
        }
    }

    internal static JsonElement? ResolveAssertionsForClass(JsonElement playbookRoot, KnowledgeSchemaMatch schemaMatch)
    {
        if (schemaMatch.SchemaFields.ValueKind == JsonValueKind.Object
            && schemaMatch.SchemaFields.TryGetProperty(FieldSpecParser.AssertionsKey, out var classAssertions)
            && classAssertions.ValueKind == JsonValueKind.Object)
        {
            return classAssertions;
        }

        if (playbookRoot.ValueKind != JsonValueKind.Object
            || !playbookRoot.TryGetProperty(FieldSpecParser.AssertionsKey, out var rootAssertions)
            || rootAssertions.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (rootAssertions.TryGetProperty("page_classes", out var pageClasses) && pageClasses.ValueKind == JsonValueKind.Array)
        {
            var matched = false;
            foreach (var entry in pageClasses.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String
                    && string.Equals(entry.GetString(), schemaMatch.PageClass, StringComparison.Ordinal))
                {
                    matched = true;
                    break;
                }
            }

            return matched ? rootAssertions : null;
        }

        return rootAssertions;
    }

    internal bool TryResolveRecordFields(string url, out HashSet<string> fieldNames)
    {
        fieldNames = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var resolved = playbookSeedResolver.ResolveExtended(new PlaybookResolveOptions(url.Trim()));
        if (!resolved.Ok || string.IsNullOrWhiteSpace(resolved.RawWinningPlaybookJson))
        {
            return false;
        }

        var playbookRoot = PlaybookGenomeMerger.ParseRoot(resolved.RawWinningPlaybookJson);
        if (!KnowledgeSchemaPlanner.TryMatch(playbookRoot, url.Trim(), out var schemaMatch, out _) || schemaMatch is null)
        {
            return false;
        }

        try
        {
            var plan = FieldSpecParser.ParseFromSchemaFields(schemaMatch.SchemaFields);
            if (plan.Records is null)
            {
                return false;
            }

            foreach (var key in plan.Records.Fields.Keys)
            {
                fieldNames.Add(key);
            }

            return fieldNames.Count > 0;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static OccamBackendPolicy ResolveEffectiveBackendPolicy(
        OccamBackendPolicy requested,
        string? playbookPreferredBackend)
    {
        if (string.IsNullOrWhiteSpace(playbookPreferredBackend))
        {
            return requested;
        }

        if (requested != OccamBackendPolicy.HttpThenBrowser)
        {
            return requested;
        }

        return OccamBackendPolicyParser.TryParse(playbookPreferredBackend, out var parsed)
            ? parsed
            : requested;
    }

    private static bool ShouldRetryWithBrowser(string? failureCode)
    {
        var normalized = FailureCodeStrings.Normalize(failureCode);
        return normalized is "http_401" or "http_403" or "http_429" or "timeout" or "extraction_failed";
    }

    private static string FormatSchemaFailureMessage(string? code) => code switch
    {
        "playbook_not_found" => "No playbook for URL.",
        "knowledge_schema_missing" => "Playbook has no knowledge_schema block.",
        "page_class_unmatched" => "URL did not match any page_class and no default schema exists.",
        "knowledge_schema_empty" => "Matched page class has zero schema fields.",
        _ => $"Knowledge schema not applicable: {code}.",
    };

    private static IReadOnlyList<KnowledgeFact> BuildFacts(
        FieldExtractionPlan plan,
        JsonElement data,
        IReadOnlyDictionary<string, string>? raw)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<KnowledgeFact>();
        }

        var facts = new List<KnowledgeFact>();
        foreach (var field in plan.Fields)
        {
            if (!data.TryGetProperty(field.Key, out var value))
            {
                continue;
            }

            var text = FormatFactValue(value);
            var rawText = value.ValueKind == JsonValueKind.Null && raw is not null && raw.TryGetValue(field.Key, out var r)
                ? r
                : null;
            facts.Add(new KnowledgeFact(field.Key, text, field.Value.Selector, field.Value.Unit, rawText));
        }

        return facts;
    }

    /// <summary>
    /// One response-level description per record field that carries a unit or a scaling step.
    /// Deliberately omits transform lists and source paths: weak models re-apply them.
    /// </summary>
    internal static IReadOnlyDictionary<string, RecordFieldSchema>? BuildRecordSchema(RecordsSpec records)
    {
        var schema = new Dictionary<string, RecordFieldSchema>(StringComparer.Ordinal);
        foreach (var (name, spec) in records.Fields)
        {
            var transforms = spec.EffectiveTransforms;
            var divides = transforms.Any(t => t.StartsWith("divide:", StringComparison.Ordinal));
            var scales = transforms.Any(FieldTransformVocabulary.IsScaling);
            if (spec.Unit is null && !scales)
            {
                continue;
            }

            var note = divides
                ? "Already converted from source minor units; use as-is."
                : scales ? "Already converted from source units; use as-is." : null;
            schema[name] = new RecordFieldSchema(spec.Unit, true, note);
        }

        return schema.Count == 0 ? null : schema;
    }

    private static string FormatFactValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => string.Empty,
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Array => string.Join(
            "; ",
            value.EnumerateArray()
                .Select(FormatFactValue)
                .Where(v => !string.IsNullOrWhiteSpace(v))),
        _ => value.GetRawText(),
    };
}

public sealed record KnowledgeFact(string Name, string Value, string Selector, string? Unit = null, string? Raw = null);

public sealed record RecordFieldSchema(string? Unit, bool Final, string? Note);

public sealed record KnowledgeExtractMeta(string KoId);

public sealed class KnowledgeExtractResult
{
    public required bool Ok { get; init; }
    public required string Url { get; init; }
    public string? PlaybookId { get; init; }
    public string? PageClass { get; init; }
    public IReadOnlyList<KnowledgeFact>? Facts { get; init; }
    public JsonElement? Records { get; init; }
    public int? RecordCount { get; init; }
    public string? RecordKey { get; init; }
    public int? RecordsDeduped { get; init; }
    public IReadOnlyDictionary<string, RecordFieldSchema>? RecordSchema { get; init; }
    public string[]? Warnings { get; init; }
    public WorkerPaginationInfo? Pagination { get; init; }
    public bool? Empty { get; init; }
    public int? DeclaredTotal { get; init; }
    public KnowledgeExtractMeta? Meta { get; init; }
    public int LatencyMs { get; init; }
    public string? Backend { get; init; }
    public double Confidence { get; init; }
    public string? FailureCode { get; init; }
    public string? FailureDetail { get; init; }
    public string? FailureMessage { get; init; }
    public IReadOnlyList<KnowledgeFact>? PartialFacts { get; init; }

    public static KnowledgeExtractResult Failed(
        string url,
        string failureCode,
        string message,
        string? playbookId = null,
        string? pageClass = null,
        int latencyMs = 0,
        IReadOnlyList<KnowledgeFact>? partialFacts = null,
        string? failureDetail = null) =>
        new()
        {
            Ok = false,
            Url = url,
            FailureCode = failureCode,
            FailureDetail = failureDetail,
            FailureMessage = message,
            PlaybookId = playbookId,
            PageClass = pageClass,
            LatencyMs = latencyMs,
            PartialFacts = partialFacts,
        };
}
