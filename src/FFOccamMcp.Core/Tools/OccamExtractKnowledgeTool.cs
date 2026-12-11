using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using OccamMcp.Core.Agent;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Services;
using OccamMcp.Core.Workers;
using ModelContextProtocol.Server;

namespace OccamMcp.Core.Tools;

[McpServerToolType]
public sealed class OccamExtractKnowledgeTool(WorkerPaths workerPaths, KnowledgeExtractService extractService)
{
    [McpServerTool(Name = "occam_extract_knowledge"), Description("Extract typed structured fields from a page (e.g. title, price, author) as facts[], driven by the site's playbook knowledge_schema. Use when you need specific data points, not prose; requires a resolvable schema for the host (check with occam_playbook_resolve).")]
    public string ExtractKnowledge(
        [Description("HTTP(S) URL or search handle (same host as occam_playbook_resolve).")] string url,
        [Description("Backend policy: http, browser, or http_then_browser. Default from playbook routing or http_then_browser.")] string backend_policy = "http_then_browser",
        [Description("Optional session profile id — loads headers and Playwright storageState (browser fallback) from OCCAM_SESSIONS_ROOT/<id>.json.")] string? session_profile = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(url))
        {
            return SerializeFailure(string.Empty, "invalid_arguments", "url is required.");
        }

        if (!OccamBackendPolicyParser.TryParse(backend_policy, out var policy))
        {
            return SerializeFailure(url.Trim(), "invalid_arguments", "backend_policy must be http, browser, or http_then_browser.");
        }

        if (!workerPaths.IsConfigured)
        {
            var home = Environment.GetEnvironmentVariable("OCCAM_HOME");
            var diag = string.IsNullOrWhiteSpace(home)
                ? "OCCAM_HOME is not set. Set it to the Occam install root, then run occam doctor."
                : $"Workers not found at OCCAM_HOME={home}. Run occam doctor to install.";
            return SerializeFailure(url.Trim(), "workers_unavailable", diag);
        }

        var result = extractService.Extract(url.Trim(), policy, session_profile, cancellationToken);
        if (result.Ok)
        {
            return JsonSerializer.Serialize(
                OccamExtractKnowledgeResponseMapper.MapSuccess(result),
                OccamExtractKnowledgeJsonContext.Default.OccamExtractKnowledgeSuccessResponse);
        }

        return JsonSerializer.Serialize(
            OccamExtractKnowledgeResponseMapper.MapFailure(result),
            OccamExtractKnowledgeJsonContext.Default.OccamExtractKnowledgeFailureResponse);
    }

    private static string SerializeFailure(string url, string code, string message)
    {
        var hints = FailureAgentHints.ForCode(code);
        return JsonSerializer.Serialize(
            new OccamExtractKnowledgeFailureResponse(
                false,
                url,
                code,
                message,
                null,
                null,
                null,
                hints is null ? null : new OccamExtractFailureAgentHintsInfo(hints.Decisions),
                0),
            OccamExtractKnowledgeJsonContext.Default.OccamExtractKnowledgeFailureResponse);
    }
}

internal static class OccamExtractKnowledgeResponseMapper
{
    public static OccamExtractKnowledgeSuccessResponse MapSuccess(KnowledgeExtractResult result) =>
        new(
            true,
            result.Url,
            result.PlaybookId ?? string.Empty,
            result.PageClass ?? string.Empty,
            result.Facts?.Select(MapFact).ToArray() ?? Array.Empty<OccamKnowledgeFactInfo>(),
            new OccamExtractKnowledgeMetaInfo(result.Meta!.KoId),
            result.LatencyMs,
            result.Backend,
            result.Confidence,
            new OccamExtractKnowledgeReceiptInfo(result.Confidence, result.LatencyMs),
            result.Records,
            result.RecordCount,
            result.RecordKey,
            result.RecordsDeduped,
            result.RecordSchema?.ToDictionary(
                p => p.Key,
                p => new OccamRecordFieldSchemaInfo(p.Value.Unit, p.Value.Final, p.Value.Note),
                StringComparer.Ordinal),
            result.Warnings,
            OccamPaginationInfo.From(result.Pagination),
            result.Empty,
            result.DeclaredTotal);

    private static OccamKnowledgeFactInfo MapFact(KnowledgeFact f) => new(f.Name, f.Value, f.Selector, f.Unit, f.Raw);

    public static OccamExtractKnowledgeFailureResponse MapFailure(KnowledgeExtractResult result)
    {
        var code = FailureCodeStrings.Normalize(result.FailureCode ?? "extraction_failed");
        var hints = FailureAgentHints.ForCode(code);
        return new(
            false,
            result.Url,
            code,
            result.FailureMessage ?? "Knowledge extract failed.",
            result.PlaybookId,
            result.PageClass,
            result.PartialFacts?.Select(MapFact).ToArray(),
            hints is null ? null : new OccamExtractFailureAgentHintsInfo(hints.Decisions),
            result.LatencyMs,
            result.FailureDetail);
    }
}

public sealed record OccamKnowledgeFactInfo(
    string Name,
    string Value,
    string Selector,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Unit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Raw = null);

/// <summary>
/// Response-level description of a record field. Worded as a statement, never as an instruction:
/// no transform list or source path (a weak model re-applied divide:100 when it saw one).
/// </summary>
public sealed record OccamRecordFieldSchemaInfo(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Unit,
    bool Final,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Note);

public sealed record OccamExtractKnowledgeMetaInfo(string KoId);

/// <summary>
/// AF-3: extraction telemetry for a knowledge extract (confidence + elapsed). NOT an Occam Receipt v1:
/// it is unsigned, carries no contentHash/Merkle root, and is NOT accepted by <c>occam_verify</c>. The
/// wire field is named <c>receipt</c> for backward compatibility; treat it as extraction telemetry
/// (OD-5). See docs-audit/HONESTY-SCHEMA-MAP.md.
/// </summary>
public sealed record OccamExtractKnowledgeReceiptInfo(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    double Confidence = 0.0,
    int ElapsedMs = 0);

public sealed record OccamExtractKnowledgeSuccessResponse(
    bool Ok,
    string Url,
    string PlaybookId,
    string PageClass,
    OccamKnowledgeFactInfo[] Facts,
    OccamExtractKnowledgeMetaInfo Meta,
    int LatencyMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Backend,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    double Confidence = 0.0,
    OccamExtractKnowledgeReceiptInfo? Receipt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    JsonElement? Records = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? RecordCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? RecordKey = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? RecordsDeduped = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Dictionary<string, OccamRecordFieldSchemaInfo>? RecordSchema = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string[]? Warnings = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    OccamPaginationInfo? Pagination = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Empty = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? DeclaredTotal = null);

public sealed record OccamExtractKnowledgeFailureResponse(
    bool Ok,
    string Url,
    string FailureCode,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? PlaybookId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? PageClass,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    OccamKnowledgeFactInfo[]? PartialFacts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    OccamExtractFailureAgentHintsInfo? AgentHints,
    int LatencyMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Detail = null);

public sealed record OccamExtractFailureAgentHintsInfo(ProbeDecision[] Decisions);

[JsonSerializable(typeof(OccamExtractKnowledgeSuccessResponse))]
[JsonSerializable(typeof(OccamExtractKnowledgeFailureResponse))]
[JsonSerializable(typeof(OccamExtractFailureAgentHintsInfo))]
[JsonSerializable(typeof(OccamExtractKnowledgeReceiptInfo))]
[JsonSerializable(typeof(OccamRecordFieldSchemaInfo))]
[JsonSerializable(typeof(OccamPaginationInfo))]
[JsonSerializable(typeof(ProbeDecision))]
[JsonSerializable(typeof(ProbeDecision[]))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class OccamExtractKnowledgeJsonContext : JsonSerializerContext;
