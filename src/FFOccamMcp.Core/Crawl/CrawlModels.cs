using System.Text.Json;
using System.Text.Json.Serialization;
using OccamMcp.Core.Tools;

namespace OccamMcp.Core.Crawl;

public sealed record CrawlPageResult(
    string Url,
    bool Ok,
    string? Title,
    string? Markdown,
    string? FailureCode,
    string? Backend,
    int TokensEstimated,
    int LatencyMs);

public sealed record CrawlStoppedAt(
    int Page,
    string Url,
    string FailureCode);

public sealed record CrawlDuplicate(
    string Url,
    string DuplicateOf);

public sealed record CrawlOutcome(
    bool Ok,
    string SeedUrl,
    IReadOnlyList<CrawlPageResult> Pages,
    int Requested,
    int Succeeded,
    int Failed,
    string? ResumeToken,
    int Remaining,
    string? FailureCode = null,
    string? FailureMessage = null,
    string? Jsonl = null,
    bool? Complete = null,
    CrawlStoppedAt? StoppedAt = null,
    JsonElement[]? Records = null,
    int? RecordCount = null,
    string? RecordKey = null,
    int? RecordsDeduped = null,
    int? RecordsFilteredOut = null,
    Dictionary<string, OccamRecordFieldSchemaInfo>? RecordSchema = null,
    int? DeclaredTotal = null,
    bool? Empty = null,
    string[]? Warnings = null,
    CrawlDuplicate[]? Duplicates = null)
{
    public static CrawlOutcome Fail(string seed, string code, string message) =>
        new(false, seed, [], 0, 0, 0, null, 0, code, message);
}

/// <summary>Opaque resume payload (not a security boundary — caller-held queue/pagination state).</summary>
public sealed record CrawlResumeState(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("seed")] string Seed,
    [property: JsonPropertyName("q")] string[] Queue,
    [property: JsonPropertyName("m")] string? Mode = null,
    [property: JsonPropertyName("next")] string? NextUrl = null,
    [property: JsonPropertyName("seen")] string[]? SeenKeys = null);
