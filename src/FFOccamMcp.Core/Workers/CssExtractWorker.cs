using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using OccamMcp.Core.Extract;

namespace OccamMcp.Core.Workers;

public sealed class CssExtractWorker(WorkerPaths paths)
{
    public CssExtractResult Extract(
        string url,
        FieldExtractionPlan plan,
        int timeoutMs = 45_000,
        bool browserFallback = false,
        string? headersFile = null,
        string? storageStateFile = null,
        JsonElement? pagination = null,
        JsonElement? assertions = null)
    {
        var script = paths.CssExtractScript;
        if (string.IsNullOrWhiteSpace(script) || !File.Exists(script))
        {
            return CssExtractResult.Failure(url, "workers_unavailable", "CSS extract worker not configured.");
        }

        var fieldsFile = Path.Combine(Path.GetTempPath(), $"occam-fields-{Guid.NewGuid():N}.json");
        var started = Stopwatch.GetTimestamp();
        try
        {
            var wire = new CssExtractWireSpec
            {
                BaseSelector = plan.BaseSelector,
                Fields = ToWireFields(plan.Fields),
                Records = plan.Records is { } records
                    ? new CssRecordsWireSpec
                    {
                        Source = new CssRecordsSourceWireSpec
                        {
                            Selector = records.SourceSelector,
                            Attr = records.BaseSelector is null ? "json" : null,
                            Path = records.SourcePath,
                            BaseSelector = records.BaseSelector,
                        },
                        Key = records.Key,
                        Fields = ToWireFields(records.Fields),
                    }
                    : null,
                Pagination = pagination is { ValueKind: JsonValueKind.Object } p ? p : null,
                Assertions = assertions is { ValueKind: JsonValueKind.Object } a ? a : null,
            };
            var fieldsJson = JsonSerializer.Serialize(wire, CssExtractJsonContext.Default.CssExtractWireSpec);
            File.WriteAllText(fieldsFile, fieldsJson);

            var args = $"\"{script}\" \"{url}\" \"{fieldsFile}\"";
            if (!string.IsNullOrWhiteSpace(headersFile) && File.Exists(headersFile))
            {
                args += $" --headers-file=\"{headersFile}\"";
            }

            if (!string.IsNullOrWhiteSpace(storageStateFile) && File.Exists(storageStateFile))
            {
                args += $" --storage-state-file=\"{storageStateFile}\"";
            }

            if (browserFallback)
            {
                args += " --browser-fallback";
            }

            var psi = new ProcessStartInfo
            {
                FileName = NodeRuntime.ResolveExecutable(),
                Arguments = NodeLaunchArguments.Build(browser: false, args),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            EgressProxyConfig.ApplyTo(psi);

            using var process = WorkerProcessGroup.Start(psi);
            if (process is null)
            {
                return CssExtractResult.Failure(url, "workers_unavailable", "Failed to start CSS extract worker.");
            }

            try
            {
                var capture = NodeWorkerOutputCapture.RunAsync(process, Math.Clamp(timeoutMs, 5000, 120_000)).GetAwaiter().GetResult();
                var latency = ElapsedMs(started);
                if (capture.TimedOut)
                {
                    return CssExtractResult.Failure(url, "timeout", "CSS extract worker timed out.", latency);
                }

                var jsonLine = NodeWorkerOutputCapture.TryParseLastJsonLine(capture.StdOut);
                if (jsonLine is null)
                {
                    return CssExtractResult.Failure(
                        url,
                        "extraction_failed",
                        SummarizeNoJsonFailure(capture.StdErr, capture.ExitCode),
                        latency);
                }

                var payload = JsonSerializer.Deserialize(jsonLine, CssExtractJsonContext.Default.CssExtractResponse);
                if (payload is null)
                {
                    return CssExtractResult.Failure(url, "extraction_failed", "CSS worker JSON parse failed.", latency);
                }

                if (!payload.Ok)
                {
                    return new CssExtractResult
                    {
                        Ok = false,
                        Url = url,
                        FailureCode = MapFailure(payload.Failure),
                        FailureDetail = payload.Detail,
                        FailureMessage = payload.Message ?? payload.Failure ?? "extraction_failed",
                        Warnings = payload.Warnings,
                        LatencyMs = payload.LatencyMs > 0 ? payload.LatencyMs : latency,
                        Backend = payload.Backend,
                    };
                }

                return new CssExtractResult
                {
                    Ok = true,
                    Url = url,
                    Data = payload.Data,
                    Raw = payload.Raw,
                    Records = payload.Records,
                    RecordStats = payload.RecordStats,
                    Pagination = payload.Pagination is { NextUrl.Length: > 0 } next ? next : null,
                    Empty = payload.Empty,
                    DeclaredTotal = payload.DeclaredTotal,
                    Warnings = payload.Warnings,
                    LatencyMs = payload.LatencyMs > 0 ? payload.LatencyMs : latency,
                    HtmlBytes = payload.HtmlLength,
                    Backend = payload.Backend,
                };
            }
            finally
            {
                WorkerProcessGroup.Release(process);
            }
        }
        catch
        {
            return CssExtractResult.Failure(url, "extraction_failed", "CSS extract worker failed.");
        }
        finally
        {
            try
            {
                File.Delete(fieldsFile);
            }
            catch
            {
                // best-effort
            }
        }
    }

    private static Dictionary<string, CssFieldWireSpec> ToWireFields(IReadOnlyDictionary<string, FieldSpec> fields) =>
        fields.ToDictionary(
            pair => pair.Key,
            pair => new CssFieldWireSpec
            {
                Selector = pair.Value.Selector,
                Attr = pair.Value.Attribute,
                Multiple = pair.Value.Multiple,
                Path = pair.Value.Path,
                Transforms = pair.Value.EffectiveTransforms is { Count: > 0 } t ? [.. t] : null,
                Unit = pair.Value.Unit,
            });

    private static int ElapsedMs(long started) =>
        (int)Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds);

    private static string MapFailure(string? failure) => failure?.ToLowerInvariant() switch
    {
        "timeout" or "aborterror" => "timeout",
        "playbook_assertion_failed" => "playbook_assertion_failed",
        null or "" => "extraction_failed",
        _ when failure.StartsWith("http_", StringComparison.Ordinal) => failure,
        _ => "extraction_failed",
    };

    private static string SummarizeNoJsonFailure(string stderr, int exitCode)
    {
        if (string.IsNullOrWhiteSpace(stderr))
        {
            return exitCode == 0 ? "no_json" : $"no_json:exit_{exitCode}";
        }

        var tail = stderr.Trim();
        if (tail.Length > 240)
        {
            tail = tail[^240..];
        }

        tail = tail.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return string.IsNullOrWhiteSpace(tail) ? "no_json" : $"no_json:{tail}";
    }
}

public sealed class CssExtractResult
{
    public required bool Ok { get; init; }
    public required string Url { get; init; }
    public JsonElement Data { get; init; }
    /// <summary>Pre-transform value per scalar field whose final value is null.</summary>
    public Dictionary<string, string>? Raw { get; init; }
    /// <summary>Flat records array (worker JSON), present only when the plan declares records.</summary>
    public JsonElement? Records { get; init; }
    public CssRecordStats? RecordStats { get; init; }
    public WorkerPaginationInfo? Pagination { get; init; }
    public bool? Empty { get; init; }
    public int? DeclaredTotal { get; init; }
    public string[]? Warnings { get; init; }
    public int LatencyMs { get; init; }
    public int HtmlBytes { get; init; }
    public string? Backend { get; init; }
    public string? FailureCode { get; init; }
    public string? FailureDetail { get; init; }
    public string? FailureMessage { get; init; }

    public static CssExtractResult Failure(
        string url,
        string code,
        string message,
        int latencyMs = 0,
        string? backend = null) =>
        new()
        {
            Ok = false,
            Url = url,
            FailureCode = code,
            FailureMessage = message,
            LatencyMs = latencyMs,
            Backend = backend,
        };
}

public sealed class CssRecordStats
{
    public int Extracted { get; init; }
    public int Deduped { get; init; }
    public bool Truncated { get; init; }
}

internal sealed class CssExtractWireSpec
{
    public string? BaseSelector { get; init; }
    public required Dictionary<string, CssFieldWireSpec> Fields { get; init; }
    public CssRecordsWireSpec? Records { get; init; }
    /// <summary>Playbook <c>pagination</c> block, passed through verbatim.</summary>
    public JsonElement? Pagination { get; init; }
    /// <summary>Playbook <c>assertions</c> block, passed through verbatim.</summary>
    public JsonElement? Assertions { get; init; }
}

internal sealed class CssRecordsWireSpec
{
    public required CssRecordsSourceWireSpec Source { get; init; }
    public string? Key { get; init; }
    public required Dictionary<string, CssFieldWireSpec> Fields { get; init; }
}

internal sealed class CssRecordsSourceWireSpec
{
    public string? Selector { get; init; }
    public string? Attr { get; init; }
    public string? Path { get; init; }
    public string? BaseSelector { get; init; }
}

internal sealed class CssFieldWireSpec
{
    public required string Selector { get; init; }
    public required string Attr { get; init; }
    public bool Multiple { get; init; }
    public string? Path { get; init; }
    public string[]? Transforms { get; init; }
    public string? Unit { get; init; }
}

internal sealed class CssExtractResponse
{
    public bool Ok { get; init; }
    public string? Failure { get; init; }
    public string? Detail { get; init; }
    public string? Message { get; init; }
    public JsonElement Data { get; init; }
    public Dictionary<string, string>? Raw { get; init; }
    public JsonElement? Records { get; init; }
    [JsonPropertyName("record_stats")]
    public CssRecordStats? RecordStats { get; init; }
    public WorkerPaginationInfo? Pagination { get; init; }
    public bool? Empty { get; init; }
    [JsonPropertyName("declared_total")]
    public int? DeclaredTotal { get; init; }
    public string[]? Warnings { get; init; }
    public int LatencyMs { get; init; }
    [JsonPropertyName("html_length")]
    public int HtmlLength { get; init; }
    public string? Backend { get; init; }
}

[JsonSerializable(typeof(CssExtractWireSpec))]
[JsonSerializable(typeof(CssExtractResponse))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal partial class CssExtractJsonContext : JsonSerializerContext;
