using System.Text.Json;
using System.Text.Json.Serialization;
using OccamMcp.Core.Tools;

namespace OccamMcp.Core.Crawl;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CrawlOutcome))]
[JsonSerializable(typeof(CrawlPageResult))]
[JsonSerializable(typeof(CrawlStoppedAt))]
[JsonSerializable(typeof(CrawlDuplicate))]
[JsonSerializable(typeof(CrawlResumeState))]
[JsonSerializable(typeof(CrawlErrorResponse))]
[JsonSerializable(typeof(OccamRecordFieldSchemaInfo))]
[JsonSerializable(typeof(Dictionary<string, OccamRecordFieldSchemaInfo>))]
[JsonSerializable(typeof(JsonElement[]))]
internal partial class CrawlJsonContext : JsonSerializerContext;

public sealed record CrawlErrorResponse(CrawlFailureInfo Failure);

public sealed record CrawlFailureInfo(string Code, string Message);
