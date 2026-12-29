using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OccamMcp.Core.Composition;
using OccamMcp.Core.Crawl;
using OccamMcp.Core.Extract;
using OccamMcp.Core.Playbooks;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Services;
using OccamMcp.Core.Tools;
using OccamMcp.Core.Workers;

namespace OccamMcp.L0Gate;

/// <summary>
/// Listing records (WP1–WP3): closed JSON path + transform vocabulary, the reserved <c>records</c>
/// schema block, lint codes, the agent-facing recordSchema wording, and an end-to-end css-extract
/// run on the frozen Kufar fixture (no live network).
/// </summary>
public static class ListingRecordsUnitTests
{
    private const string ListingSchema = """
    {
      "records": {
        "source": { "selector": "script#__NEXT_DATA__", "attr": "json", "path": "props.initialState.listing.ads" },
        "key": "id",
        "fields": {
          "id":    { "path": "ad_id", "transforms": ["to_string"] },
          "title": { "path": "subject", "transforms": ["trim"] },
          "price": { "path": "price_byn", "transforms": ["parse_number", "zero_to_null", "divide:100"], "unit": "BYN" },
          "price_usd_equiv": { "path": "price_usd", "transforms": ["parse_number", "zero_to_null", "divide:100"], "unit": "USD" },
          "url":   { "path": "ad_link", "transforms": ["absolute_url"] }
        }
      },
      "total": { "selector": "script#__NEXT_DATA__", "attr": "json", "path": "props.initialState.listing.total" }
    }
    """;

    public static void Run(Action<string, bool> assert)
    {
        RunVocabulary(assert);
        RunParser(assert);
        RunLint(assert);
        RunRecordSchema(assert);
        RunWorkerOnFixture(assert);
        RunCrawlAndFilters(assert);
        Console.WriteLine("L_RECORDS_OK");
    }

    private static void RunVocabulary(Action<string, bool> assert)
    {
        assert("records/transform divide:100 valid", FieldTransformVocabulary.TryValidate("divide:100", out _));
        assert("records/transform round:2 valid", FieldTransformVocabulary.TryValidate("round:2", out _));
        foreach (var bad in new[] { "regex_replace", "divide", "divide:0", "divide:1.5", "divide:1000000001", "round:7", "trim:1", "" })
        {
            assert($"records/transform rejects \"{bad}\"", !FieldTransformVocabulary.TryValidate(bad, out _));
        }

        assert("records/path filter valid",
            JsonPathGrammar.TryValidate("props.initialState.listing.pagination[label=next].token", out _));
        assert("records/path wildcard valid", JsonPathGrammar.TryValidate("a[*].b[0]", out _));
        foreach (var bad in new[] { "", "a..b", "a[", "a[x]", "a[=v]", "a[k=]", "a]b" })
        {
            assert($"records/path rejects \"{bad}\"", !JsonPathGrammar.TryValidate(bad, out _));
        }

        var deep = string.Join('.', Enumerable.Range(0, JsonPathGrammar.MaxTokens + 1).Select(i => $"k{i}"));
        assert("records/path depth cap", !JsonPathGrammar.TryValidate(deep, out _));
    }

    private static void RunParser(Action<string, bool> assert)
    {
        using var doc = JsonDocument.Parse(ListingSchema);
        var plan = FieldSpecParser.ParseFromSchemaFields(doc.RootElement);
        assert("records/parse scalar fields exclude reserved key", plan.Fields.Count == 1 && plan.Fields.ContainsKey("total"));
        assert("records/parse records block", plan.Records is { Key: "id", SourcePath: "props.initialState.listing.ads", BaseSelector: null });
        assert("records/parse record field path + unit",
            plan.Records!.Fields["price"] is { Path: "price_byn", Unit: "BYN" } p
            && p.EffectiveTransforms.SequenceEqual(["parse_number", "zero_to_null", "divide:100"]));

        var legacy = FieldSpecParser.Parse("""{"price":{"selector":".p","divide":100}}""");
        assert("records/legacy divide maps to transforms",
            legacy.Fields["price"].EffectiveTransforms.SequenceEqual(["parse_number", "divide:100"]));

        assert("records/records-only class is valid",
            ParseThrows("""{"records":{"source":{"base_selector":"article"},"fields":{"t":{"selector":"h2"}}}}""") is null);
        assert("records/scalar named records rejected",
            ParseThrows("""{"records":{"selector":"h1"}}""")?.Contains("reserved", StringComparison.Ordinal) == true);
        assert("records/unknown transform rejected",
            ParseThrows("""{"p":{"selector":".p","transforms":["regex_replace"]}}""")?.Contains("unknown transform", StringComparison.Ordinal) == true);
        assert("records/attr json without path rejected",
            ParseThrows("""{"p":{"selector":"script","attr":"json"}}""") is not null);
        assert("records/json record field without path rejected",
            ParseThrows("""{"records":{"source":{"selector":"s","attr":"json","path":"a"},"fields":{"x":{"selector":"h1"}}}}""") is not null);
        assert("records/key must be a field",
            ParseThrows("""{"records":{"source":{"selector":"s","attr":"json","path":"a"},"key":"id","fields":{"x":{"path":"x"}}}}""") is not null);
    }

    private static void RunLint(Action<string, bool> assert)
    {
        static string Doc(string schemaClass) =>
            """{"schema_version":"1.0","id":"x.com","hosts":["x.com"],"meta":{"title":"t"},"extract":{"contentSelectors":["main"]},"agent_notes":"n","knowledge_schema":{"default":"""
            + schemaClass + "}}";

        var ok = PlaybookLinter.Lint(Doc(ListingSchema));
        assert("records/lint listing schema ready", ok is { Grade: "ready", Errors: 0, Warnings: 0 });

        var unknown = PlaybookLinter.Lint(Doc("""{"p":{"selector":".p","transforms":["divide:100","regex_replace"]}}"""));
        assert("records/lint unknown transform is error",
            !unknown.AgentReady && unknown.Issues.Any(i => i.Code == "transform_invalid" && i.Field == "knowledge_schema.default.p"));

        var badPath = PlaybookLinter.Lint(Doc("""{"p":{"selector":"script","attr":"json","path":"a..b"}}"""));
        assert("records/lint bad path is warning",
            badPath.AgentReady && badPath.Issues.Any(i => i.Code == "json_path_invalid" && i.Severity == "warning"));

        var noPath = PlaybookLinter.Lint(Doc("""{"p":{"selector":"script","attr":"json"}}"""));
        assert("records/lint json without path is error", noPath.Issues.Any(i => i.Code == "json_path_missing" && i.Severity == "error"));

        var noKey = PlaybookLinter.Lint(Doc("""{"records":{"source":{"base_selector":"article"},"fields":{"t":{"selector":"h2"}}}}"""));
        assert("records/lint records without key is warning",
            noKey.AgentReady && noKey.Issues.Any(i => i.Code == "records_key_missing"));

        var scalar = PlaybookLinter.Lint(Doc("""{"records":{"selector":"h1"}}"""));
        assert("records/lint records as scalar is error",
            !scalar.AgentReady && scalar.Issues.Any(i => i.Code == "records_reserved"));

        static string WithPagination(string pagination) =>
            """{"schema_version":"1.0","id":"x.com","hosts":["x.com"],"meta":{"title":"t"},"extract":{"contentSelectors":["main"]},"agent_notes":"n","pagination":"""
            + pagination + "}";

        var pagOk = PlaybookLinter.Lint(WithPagination(PaginationJson));
        assert("pagination/lint json cursor block ready", pagOk is { Grade: "ready", Errors: 0 });
        assert("pagination/save gate accepts block (path value mentions token)", PlaybookSchemaGate.IsSaveAcceptable(WithPagination(PaginationJson)));
        var pagNoPath = PlaybookLinter.Lint(WithPagination("""{"next":{"selector":"script#d","attr":"json"}}"""));
        assert("pagination/lint json without path is error", pagNoPath.Issues.Any(i => i.Code == "json_path_missing"));
        var pagShape = PlaybookLinter.Lint(WithPagination("""{"selector":"a.next"}"""));
        assert("pagination/lint wrong shape is error", pagShape.Issues.Any(i => i.Code == "pagination_invalid"));

        // WP6 + WP9: kufar.by seed lint + assertion lint rules
        var paths = WorkerPaths.Resolve();
        var kufarSeedPath = Path.Combine(WorkerPaths.ResolveOccamHome()!, "profiles", "playbooks", "seeds", "kufar.by.seed.json");
        assert("wp6/kufar seed file exists", File.Exists(kufarSeedPath));
        var kufarSeedJson = File.ReadAllText(kufarSeedPath);
        var kufarLint = PlaybookLinter.Lint(kufarSeedJson);
        assert("wp6/kufar seed lint grade ready", kufarLint is { Grade: "ready", Errors: 0, Warnings: 0 });
        assert("wp6/kufar seed save gate acceptable", PlaybookSchemaGate.IsSaveAcceptable(kufarSeedJson));

        static string WithAssertions(string assertions) =>
            """{"schema_version":"1.0","id":"x.com","hosts":["x.com"],"meta":{"title":"t"},"extract":{"contentSelectors":["main"]},"agent_notes":"n","knowledge_schema":{"default":{"fields":"""
            + ListingSchema + """}},"assertions":""" + assertions + "}";

        var badKey = PlaybookLinter.Lint(WithAssertions("""{"unknown_check":true}"""));
        assert("wp9/lint unknown assertion key is error", badKey.Issues.Any(i => i.Code == "assertion_unknown_key"));
        var badField = PlaybookLinter.Lint(WithAssertions("""{"unit_from":{"selector":"script","attr":"json","path":"p","field":"nope"}}"""));
        assert("wp9/lint assertion missing field is error", badField.Issues.Any(i => i.Code == "assertion_field_missing"));
        var badRange = PlaybookLinter.Lint(WithAssertions("""{"range_from":{"selector":"script","attr":"json","min_path":"a","field":"price"}}"""));
        assert("wp9/lint range_from missing max_path is error", badRange.Issues.Any(i => i.Code == "assertion_range_paths_missing"));

        // R2: multi-class playbook with unscoped root assertions is a lint error; item class is not subject to listing assertions
        const string multiClassAmbiguous = """
        {"schema_version":"1.0","id":"x.com","hosts":["x.com"],"meta":{"title":"t"},"extract":{"contentSelectors":["main"]},"agent_notes":"n",
         "genome":{"page_classes":{"listing":"/l/*","item":"/item/*"}},
         "knowledge_schema":{"listing":{"records":{"source":{"base_selector":"article"},"key":"id","fields":{"id":{"selector":".id"}}}},"item":{"title":{"selector":"h1"}}},
         "assertions":{"records_min":1}}
        """;
        var ambig = PlaybookLinter.Lint(multiClassAmbiguous);
        assert("r2/lint ambiguous root assertions across multiple classes is error",
            !ambig.AgentReady && ambig.Issues.Any(i => i.Code == "assertion_scope_ambiguous"));

        const string multiClassScoped = """
        {"schema_version":"1.0","id":"x.com","hosts":["x.com"],"meta":{"title":"t"},"extract":{"contentSelectors":["main"]},"agent_notes":"n",
         "genome":{"page_classes":{"listing":"/l/*","item":"/item/*"}},
         "knowledge_schema":{"listing":{"records":{"source":{"base_selector":"article"},"key":"id","fields":{"id":{"selector":".id"}}},"assertions":{"records_min":1}},"item":{"title":{"selector":"h1"}}}}
        """;
        var scopedLint = PlaybookLinter.Lint(multiClassScoped);
        assert("r2/lint class-scoped assertions ready", scopedLint is { Grade: "ready", Errors: 0 });
        using var scopedDoc = JsonDocument.Parse(multiClassScoped);
        assert("r2/item-class URL does not inherit listing records_min",
            KnowledgeSchemaPlanner.TryMatch(scopedDoc.RootElement, "https://x.com/item/123", out var itemMatch, out _)
            && KnowledgeExtractService.ResolveAssertionsForClass(scopedDoc.RootElement, itemMatch!) is null);
        assert("r2/listing-class URL receives listing assertions",
            KnowledgeSchemaPlanner.TryMatch(scopedDoc.RootElement, "https://x.com/l/cards", out var listMatch, out _)
            && KnowledgeExtractService.ResolveAssertionsForClass(scopedDoc.RootElement, listMatch!) is not null);
    }

    private const string PaginationJson = """
    {"next":{"selector":"script#__NEXT_DATA__","attr":"json","path":"props.initialState.listing.pagination[label=next].token","param":"cursor"}}
    """;

    private static void RunRecordSchema(Action<string, bool> assert)
    {
        using var doc = JsonDocument.Parse(ListingSchema);
        var plan = FieldSpecParser.ParseFromSchemaFields(doc.RootElement);
        var schema = KnowledgeExtractService.BuildRecordSchema(plan.Records!);
        assert("records/schema covers unit fields only",
            schema is not null && schema.Keys.Order().SequenceEqual(["price", "price_usd_equiv"]));
        assert("records/schema price wording",
            schema!["price"] == new RecordFieldSchema("BYN", true, "Already converted from source minor units; use as-is."));
    }

    private static void RunWorkerOnFixture(Action<string, bool> assert)
    {
        var paths = WorkerPaths.Resolve();
        if (!paths.IsCssExtractConfigured)
        {
            assert("records/worker configured", false);
            return;
        }

        var savedPrivate = Environment.GetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS");
        Process? fixtureProcess = null;
        try
        {
            var fixture = L9GoldenRunner.StartGoldenFixtureProcess().GetAwaiter().GetResult();
            fixtureProcess = fixture.Process;
            assert("records/fixture server", fixture.Url is not null);
            if (fixture.Url is null)
            {
                return;
            }

            Environment.SetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS", "1");
            // Step 1: extract p1/p2 using the REAL profiles/playbooks/seeds/kufar.by.seed.json
            var kufarSeedPath = Path.Combine(WorkerPaths.ResolveOccamHome()!, "profiles", "playbooks", "seeds", "kufar.by.seed.json");
            var kufarSeedJson = File.ReadAllText(kufarSeedPath);
            using var kufarSeedDoc = JsonDocument.Parse(kufarSeedJson);
            var listingClass = kufarSeedDoc.RootElement.GetProperty("knowledge_schema").GetProperty("listing");
            var plan = FieldSpecParser.ParseFromSchemaFields(listingClass);
            var kufarPagination = kufarSeedDoc.RootElement.GetProperty("pagination");
            var kufarAssertions = listingClass.GetProperty("assertions");

            var p1Url = $"{fixture.Url.TrimEnd('/')}/l/kufar-listing-p1";
            var extract = new CssExtractWorker(paths).Extract(p1Url, plan, pagination: kufarPagination, assertions: kufarAssertions);
            assert($"records/worker ok ({extract.FailureCode ?? "-"}: {extract.FailureMessage ?? "-"})", extract.Ok);
            if (!extract.Ok || extract.Records is not { ValueKind: JsonValueKind.Array } records)
            {
                assert("records/worker returned records", false);
                return;
            }

            assert($"records/fixture count 5 (got {records.GetArrayLength()})", records.GetArrayLength() == 5);
            var first = records[0];
            assert("records/first price is JSON number 1300",
                first.GetProperty("price") is { ValueKind: JsonValueKind.Number } price && price.GetDecimal() == 1300m);
            assert("records/first usd 428.51", first.GetProperty("price_usd_equiv").GetDecimal() == 428.51m);
            assert("records/id is a string", first.GetProperty("id") is { ValueKind: JsonValueKind.String } id && id.GetString() == "1099704878");
            decimal?[] expectedP1Prices = [1300m, 1250m, null, 2073.34m, 680m];
            var p1PricesMatch = records.GetArrayLength() == expectedP1Prices.Length
                && Enumerable.Range(0, expectedP1Prices.Length).All(i =>
                {
                    var el = records[i].GetProperty("price");
                    return expectedP1Prices[i] is null
                        ? el.ValueKind == JsonValueKind.Null
                        : el.ValueKind == JsonValueKind.Number && el.GetDecimal() == expectedP1Prices[i];
                });
            assert("records/p1 prices exact [1300,1250,null,2073.34,680]", p1PricesMatch);
            assert("records/flat record has no price_byn", !first.TryGetProperty("price_byn", out _));
            assert("records/no warnings on clean fixture", extract.Warnings is null);
            assert("wp9/declaredTotal from fixture JSON-LD", extract.DeclaredTotal == 8);
            assert("pagination/p1 nextUrl from playbook",
                extract.Pagination is { Source: "playbook" } next
                && next.NextUrl.StartsWith(p1Url + "?cursor=", StringComparison.Ordinal));

            // WP9: ×100 variant (divide:100 removed) fails with playbook_assertion_failed
            using var badScaleDoc = JsonDocument.Parse(listingClass.GetRawText().Replace("\"divide:100\"", "\"trim\"", StringComparison.Ordinal));
            var badScalePlan = FieldSpecParser.ParseFromSchemaFields(badScaleDoc.RootElement);
            var badScaleExtract = new CssExtractWorker(paths).Extract(p1Url, badScalePlan, assertions: kufarAssertions);
            assert("wp9/x100 variant fails playbook_assertion_failed",
                !badScaleExtract.Ok
                && badScaleExtract.FailureCode == "playbook_assertion_failed"
                && badScaleExtract.FailureDetail == "price_out_of_declared_range");

            var last = new CssExtractWorker(paths).Extract(
                $"{fixture.Url.TrimEnd('/')}/l/kufar-listing-p2", plan, pagination: kufarPagination, assertions: kufarAssertions);
            assert("pagination/p2 (4 records, no pagination)",
                last.Ok && last.Pagination is null && last.Records is { ValueKind: JsonValueKind.Array } p2Arr && p2Arr.GetArrayLength() == 4);
            var unionIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in records.EnumerateArray()) unionIds.Add(r.GetProperty("id").GetString()!);
            foreach (var r in last.Records!.Value.EnumerateArray()) unionIds.Add(r.GetProperty("id").GetString()!);
            assert("records/p1+p2 dedupe yields 8 unique", unionIds.Count == 8);

            var wire = JsonSerializer.Serialize(
                OccamExtractKnowledgeResponseMapper.MapSuccess(new KnowledgeExtractResult
                {
                    Ok = true,
                    Url = "https://www.kufar.by/l/r~minsk/videokarty",
                    PlaybookId = "fixture",
                    PageClass = "default",
                    Facts = [],
                    Records = records,
                    RecordCount = records.GetArrayLength(),
                    RecordKey = plan.Records!.Key,
                    RecordsDeduped = extract.RecordStats?.Deduped ?? 0,
                    RecordSchema = KnowledgeExtractService.BuildRecordSchema(plan.Records),
                    Pagination = extract.Pagination,
                    Meta = new KnowledgeExtractMeta("ko"),
                }),
                OccamExtractKnowledgeJsonContext.Default.OccamExtractKnowledgeSuccessResponse);
            assert("records/wire carries recordSchema unit", wire.Contains("\"recordSchema\":{\"price\":{\"unit\":\"BYN\",\"final\":true", StringComparison.Ordinal));
            assert("records/wire price is a number", wire.Contains("\"price\":1300,", StringComparison.Ordinal));
            assert("records/wire has no transform list", !wire.Contains("divide", StringComparison.Ordinal) && !wire.Contains("transforms", StringComparison.Ordinal));
            assert("records/wire has no source path", !wire.Contains("price_byn", StringComparison.Ordinal) && !wire.Contains("__NEXT_DATA__", StringComparison.Ordinal));
            assert("pagination/wire camelCase nextUrl", wire.Contains("\"pagination\":{\"nextUrl\":", StringComparison.Ordinal));

            var transcodeNoNext = JsonSerializer.Serialize(
                new OccamPaginationInfo("https://x.example/?page=2", "rel_next"),
                OccamTranscodeJsonContext.Default.OccamPaginationInfo);
            assert("pagination/transcode wire shape", transcodeNoNext == "{\"nextUrl\":\"https://x.example/?page=2\",\"source\":\"rel_next\"}");

            // Local-tier playbook with pagination → TranscodePipeline emits nextUrl on auto, omits on off.
            var localRoot = Path.Combine(Path.GetTempPath(), $"occam-pag-local-{Guid.NewGuid():N}");
            Directory.CreateDirectory(localRoot);
            var savedLocal = PlaybookPaths.LocalRootOverrideForTests;
            try
            {
                var host = new Uri(p1Url).Host;
                File.WriteAllText(
                    Path.Combine(localRoot, $"{host}.json"),
                    kufarSeedJson
                        .Replace("\"id\": \"kufar.by\"", $"\"id\": \"{host}\"", StringComparison.Ordinal)
                        .Replace("[\"kufar.by\"]", $"[\"{host}\"]", StringComparison.Ordinal));
                PlaybookPaths.LocalRootOverrideForTests = localRoot;

                var services = new ServiceCollection();
                services.AddOccamCore();
                using var sp = services.BuildServiceProvider();
                var pipeline = sp.GetRequiredService<TranscodePipeline>();

                var autoOutcome = pipeline.TranscodeAsync(
                    p1Url,
                    OccamBackendPolicy.Http,
                    new OccamTranscodeOptions { PlaybookPolicy = PlaybookPolicy.Auto },
                    CancellationToken.None).GetAwaiter().GetResult();
                assert("pagination/transcode local-tier auto emits nextUrl",
                    autoOutcome.Ok
                    && autoOutcome.Pagination is { Source: "playbook" } autoNext
                    && autoNext.NextUrl.StartsWith(p1Url + "?cursor=", StringComparison.Ordinal));

                var offOutcome = pipeline.TranscodeAsync(
                    p1Url,
                    OccamBackendPolicy.Http,
                    new OccamTranscodeOptions { PlaybookPolicy = PlaybookPolicy.Off },
                    CancellationToken.None).GetAwaiter().GetResult();
                assert("pagination/transcode playbook_policy=off omits playbook pagination",
                    offOutcome.Ok && offOutcome.Pagination is null);

                // Step 2: real CrawlService → KnowledgeExtractService DI chain (p1 → ?cursor= → p2, 8 unique)
                var realCrawl = new CrawlService(
                    sp.GetRequiredService<MapService>(),
                    pipeline,
                    sp.GetRequiredService<KnowledgeExtractService>())
                {
                    PolitenessDelayMs = 0,
                };
                var chain = realCrawl.CrawlAsync(
                    p1Url, null, 5, 32, "sitemap", OccamBackendPolicy.Http,
                    null, true, null, null, "auto", false, CancellationToken.None,
                    follow: "pagination", output: "records").GetAwaiter().GetResult();
                assert($"wp5/real DI chain p1->p2 ok (8 unique, deduped 1, complete=true; got ok={chain.Ok}, count={chain.RecordCount}, deduped={chain.RecordsDeduped}, complete={chain.Complete})",
                    chain.Ok && chain.RecordCount == 8 && chain.RecordsDeduped == 1 && chain.DeclaredTotal == 8 && chain.Complete == true && chain.Pages.Count == 0);

                // R1: unknown filter field fails BEFORE first fetch
                var badFilter = realCrawl.CrawlAsync(
                    p1Url, null, 5, 32, "sitemap", OccamBackendPolicy.Http,
                    null, true, null, null, "auto", false, CancellationToken.None,
                    follow: "pagination", output: "records", filters: """{"bogus_field":{"lte":100}}""").GetAwaiter().GetResult();
                assert("r1/unknown filter field rejected before first fetch",
                    !badFilter.Ok && badFilter.FailureCode == "invalid_arguments" && badFilter.Requested == 0);

                // R3: output=records with playbook_policy=off → invalid_arguments
                var recordsOff = realCrawl.CrawlAsync(
                    p1Url, null, 5, 32, "sitemap", OccamBackendPolicy.Http,
                    null, true, null, null, "off", false, CancellationToken.None,
                    follow: "pagination", output: "records").GetAwaiter().GetResult();
                assert("r3/output=records with playbook_policy=off is invalid_arguments",
                    !recordsOff.Ok && recordsOff.FailureCode == "invalid_arguments");

                var repeated = CrawlService.EncodeResume(new CrawlResumeState(1, p1Url, [p1Url, p1Url]));
                var deduped = realCrawl.CrawlAsync(
                    null, repeated, 2, 32, "sitemap", OccamBackendPolicy.Http,
                    null, true, 128, null, "off", false, CancellationToken.None).GetAwaiter().GetResult();
                var expectedTitle = CrawlPageIdentity.TitleOf(offOutcome.Markdown, offOutcome.DocumentTitle);
                assert($"crawl/pipeline keeps the source title under a budget and drops repeats (title={deduped.Pages.FirstOrDefault()?.Title})",
                    deduped.Succeeded == 2 && deduped.Pages.Count == 1
                    && deduped.Duplicates is [{ } repeat] && repeat.DuplicateOf == p1Url
                    && offOutcome.DocumentTitle is not null
                    && expectedTitle is not null && deduped.Pages[0].Title == expectedTitle);
            }
            finally
            {
                PlaybookPaths.LocalRootOverrideForTests = savedLocal;
                try { Directory.Delete(localRoot, recursive: true); } catch { }
            }
        }
        finally
        {
            if (fixtureProcess is { HasExited: false })
            {
                try
                {
                    fixtureProcess.Kill(entireProcessTree: true);
                }
                catch
                {
                    // best effort
                }
            }

            Environment.SetEnvironmentVariable(
                "OCCAM_ALLOW_PRIVATE_URLS",
                string.IsNullOrWhiteSpace(savedPrivate) ? null : savedPrivate);
        }
    }

    private static void RunCrawlAndFilters(Action<string, bool> assert)
    {
        // --- RecordFilterSet unit cases ---
        assert("wp5/filter parse valid lte + or_null",
            RecordFilterSet.TryParse("""{"price":{"lte":1000,"or_null":true}}""", out var withNull, out _));
        assert("wp5/filter parse rejects non-bool or_null",
            !RecordFilterSet.TryParse("""{"price":{"lte":1000,"or_null":"yes"}}""", out _, out _));
        assert("wp5/filter parse rejects unknown op",
            !RecordFilterSet.TryParse("""{"price":{"regex":"100"}}""", out _, out _));

        using var recNum = JsonDocument.Parse("""{"id":"1","price":800,"title":"RTX 3060"}""");
        using var recHigh = JsonDocument.Parse("""{"id":"2","price":1300,"title":"RTX 3060"}""");
        using var recNull = JsonDocument.Parse("""{"id":"3","price":null,"title":"RTX 3060"}""");
        using var recMissing = JsonDocument.Parse("""{"id":"4","title":"RTX 3060"}""");

        assert("wp5/filter or_null=true keeps null and missing",
            withNull!.Matches(recNum.RootElement)
            && !withNull.Matches(recHigh.RootElement)
            && withNull.Matches(recNull.RootElement)
            && withNull.Matches(recMissing.RootElement));

        RecordFilterSet.TryParse("""{"price":{"lte":1000}}""", out var noNull, out _);
        assert("wp5/filter default excludes null and missing",
            noNull!.Matches(recNum.RootElement)
            && !noNull.Matches(recNull.RootElement)
            && !noNull.Matches(recMissing.RootElement));

        // --- Resume token v1 + v2 compatibility ---
        var v1Token = CrawlService.EncodeResume(new CrawlResumeState(1, "https://example.com/", ["https://example.com/a"]));
        assert("wp5/resume v1 still decodes", CrawlService.TryDecodeResume(v1Token, out var v1State, out _) && v1State.Version == 1);
        var v2Token = CrawlService.EncodeResume(new CrawlResumeState(2, "https://example.com/", [], Mode: "pagination", NextUrl: "https://example.com/?cursor=2", SeenKeys: ["ABC"]));
        assert("wp5/resume v2 decodes", CrawlService.TryDecodeResume(v2Token, out var v2State, out _) && v2State.NextUrl == "https://example.com/?cursor=2");

        // --- CrawlService 3-page chain: dedupe across pages + partial failure on page 3 + filters ---
        var services = new ServiceCollection();
        services.AddOccamCore();
        using var sp = services.BuildServiceProvider();
        var mapService = sp.GetRequiredService<MapService>();
        var pipeline = sp.GetRequiredService<TranscodePipeline>();

        using var p1Json = JsonDocument.Parse("""[{"id":"1","price":800},{"id":"2","price":1300},{"id":"3","price":null}]""");
        using var p2Json = JsonDocument.Parse("""[{"id":"2","price":1300},{"id":"4","price":650}]""");

        var crawlPartial = new CrawlService(mapService, pipeline)
        {
            PolitenessDelayMs = 0,
            ExtractOverrideForTests = (u, _, _) =>
            {
                if (u.EndsWith("p1", StringComparison.Ordinal))
                {
                    return Task.FromResult(new KnowledgeExtractResult
                    {
                        Ok = true, Url = u, RecordKey = "id", Records = p1Json.RootElement,
                        DeclaredTotal = 5,
                        Pagination = new WorkerPaginationInfo { NextUrl = "https://shop.example/p2", Source = "playbook" },
                    });
                }
                if (u.EndsWith("p2", StringComparison.Ordinal))
                {
                    return Task.FromResult(new KnowledgeExtractResult
                    {
                        Ok = true, Url = u, RecordKey = "id", Records = p2Json.RootElement,
                        DeclaredTotal = 5,
                        Pagination = new WorkerPaginationInfo { NextUrl = "https://shop.example/p3", Source = "playbook" },
                    });
                }
                return Task.FromResult(KnowledgeExtractResult.Failed(u, "timeout", "page 3 timed out"));
            },
        };

        var partial = crawlPartial.CrawlAsync(
            "https://shop.example/p1", null, 5, 32, "sitemap", OccamBackendPolicy.Http,
            null, true, null, null, "auto", false, CancellationToken.None,
            follow: "pagination", output: "records", filters: """{"price":{"lte":1000,"or_null":true}}""").GetAwaiter().GetResult();

        assert("wp5/partial ok=true complete=false", partial.Ok && partial.Complete == false);
        assert("wp5/partial stoppedAt page 3 timeout", partial.StoppedAt is { Page: 3, FailureCode: "timeout", Url: "https://shop.example/p3" });
        assert("wp5/partial deduped 1 cross-page dup", partial.RecordsDeduped == 1);
        assert("wp5/partial filtered out 1300, kept 800/null/650", partial.RecordCount == 3 && partial.RecordsFilteredOut == 1);
        assert("wp5/partial resume_token points to failing p3",
            !string.IsNullOrEmpty(partial.ResumeToken)
            && CrawlService.TryDecodeResume(partial.ResumeToken, out var resState, out _)
            && resState.NextUrl == "https://shop.example/p3");

        // --- Complete vs declaredTotal honesty ---
        var crawlComplete = new CrawlService(mapService, pipeline)
        {
            PolitenessDelayMs = 0,
            ExtractOverrideForTests = (u, _, _) => Task.FromResult(new KnowledgeExtractResult
            {
                Ok = true, Url = u, RecordKey = "id", Records = p1Json.RootElement,
                DeclaredTotal = 3,
            }),
        };
        var done = crawlComplete.CrawlAsync(
            "https://shop.example/p1", null, 5, 32, "sitemap", OccamBackendPolicy.Http,
            null, true, null, null, "auto", false, CancellationToken.None,
            follow: "pagination", output: "records").GetAwaiter().GetResult();
        assert("wp5/complete true when unique == declaredTotal", done.Ok && done.Complete == true && done.DeclaredTotal == 3 && done.Pages.Count == 0);

        // R4: empty:true only when site-declared empty_result matches AND unique == 0 across the crawl
        using var emptyArr = JsonDocument.Parse("[]");
        var crawlEmpty = new CrawlService(mapService, pipeline)
        {
            PolitenessDelayMs = 0,
            ExtractOverrideForTests = (u, _, _) => Task.FromResult(new KnowledgeExtractResult
            {
                Ok = true, Url = u, RecordKey = "id", Records = emptyArr.RootElement, Empty = true,
            }),
        };
        var emptyOutcome = crawlEmpty.CrawlAsync(
            "https://shop.example/empty", null, 5, 32, "sitemap", OccamBackendPolicy.Http,
            null, true, null, null, "auto", false, CancellationToken.None,
            follow: "pagination", output: "records").GetAwaiter().GetResult();
        assert("r4/empty:true when empty_result matched and unique==0", emptyOutcome.Ok && emptyOutcome.Empty == true && emptyOutcome.RecordCount == 0);

        var crawlMixedEmpty = new CrawlService(mapService, pipeline)
        {
            PolitenessDelayMs = 0,
            ExtractOverrideForTests = (u, _, _) => u.EndsWith("p1", StringComparison.Ordinal)
                ? Task.FromResult(new KnowledgeExtractResult
                {
                    Ok = true, Url = u, RecordKey = "id", Records = p1Json.RootElement,
                    Pagination = new WorkerPaginationInfo { NextUrl = "https://shop.example/p2", Source = "playbook" },
                })
                : Task.FromResult(new KnowledgeExtractResult
                {
                    Ok = true, Url = u, RecordKey = "id", Records = emptyArr.RootElement, Empty = true,
                }),
        };
        var mixedOutcome = crawlMixedEmpty.CrawlAsync(
            "https://shop.example/p1", null, 5, 32, "sitemap", OccamBackendPolicy.Http,
            null, true, null, null, "auto", false, CancellationToken.None,
            follow: "pagination", output: "records").GetAwaiter().GetResult();
        assert("r4/empty omitted when unique>0 across crawl", mixedOutcome.Ok && mixedOutcome.Empty is null && mixedOutcome.RecordCount == 3);
    }

    private static string? ParseThrows(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            _ = FieldSpecParser.ParseFromSchemaFields(doc.RootElement);
            return null;
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
    }
}
