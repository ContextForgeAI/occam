using OccamMcp.Core.Compile;
using OccamMcp.Core.Knowledge;

namespace OccamMcp.L0Gate;

internal static class SectionIndexUnitTests
{
    public static void Run(Action<string, bool> assert)
    {
        const string markdown = """
            # HTTP Semantics

            ## Unauthorized deployment notes

            Unauthorized audit log prose.

            ## 15.5.2 401 Unauthorized {#section-15.5.2}

            The 401 status code indicates missing valid authentication credentials.
            """;
        var index = SectionIndex.Build(markdown);
        var numeric = SectionRanker.Select(index, "401 Unauthorized");
        assert("section index numeric heading coverage", numeric.Section?.Heading.StartsWith("15.5.2 401", StringComparison.Ordinal) == true);
        assert("section index trace observable", numeric.Trace.First().Reasons.Contains("heading_coverage"));

        var fragment = SectionRanker.Select(index, null, "section%2D15.5.2");
        assert("section index encoded fragment exact", fragment.FragmentResolved && fragment.MatchedAnchor == "section-15.5.2");
        var malformed = SectionRanker.Select(index, null, "%not-encoded");
        assert("section index malformed fragment bounded miss", malformed.Status == FocusMatchStatus.Miss && !malformed.FragmentResolved);

        const string tocMarkdown = """
            # Module

            ## client_max_body_size index

            - [client_max_body_size](#client_max_body_size)

            ## Request body limit {#client_max_body_size}

            Sets the maximum allowed size of the client request body.
            """;
        var tocIndex = SectionIndex.Build(tocMarkdown);
        var selected = SectionRanker.Select(tocIndex, "client_max_body_size");
        assert("section index exact anchor beats toc", selected.Section?.Heading == "Request body limit");
        assert("section index toc penalty traced", selected.Trace.Any(trace => trace.Reasons.Contains("index_penalty")));

        var intent = FocusIntent.FromUrl("https://example.com/rfc#section%2D15.5.2");
        assert("focus intent strips fetch fragment", intent.FetchUrl == "https://example.com/rfc");
        assert("focus intent decodes local fragment", intent.Fragment == "section-15.5.2");

        const string promisesMarkdown = """
            # Using promises

            A Promise is an object representing the eventual completion or failure of an asynchronous operation.

            ## Error handling

            ### Chaining after a catch

            You can chain after a catch and continue the promise chain.
            """;
        var promisesIndex = SectionIndex.Build(promisesMarkdown);
        var promises = SectionRanker.Select(promisesIndex, "promise chain catch");
        assert(
            "section index heading coverage beats definitional intro",
            promises.Section?.Heading.Contains("Chaining after a catch", StringComparison.Ordinal) == true);
        assert(
            "section index definitional intro defers to richer heading",
            promises.Trace.Any(trace =>
                trace.Reasons.Contains("definitional_answer")
                && promisesIndex.Sections.First(section => section.Ordinal == trace.Ordinal).Heading == "Using promises")
            == false);

        const string closuresMarkdown = """
            # Functions

            Functions group reusable statements.

            ### Closures

            A closure is any piece of source code that refers to variables outside its own scope.
            """;
        var closures = SectionRanker.Select(SectionIndex.Build(closuresMarkdown), "functions closures");
        assert(
            "section index closures keeps definitional leaf",
            closures.Section?.Heading == "Closures");

        AssertAuditFocusCases(assert);
    }

    // A01–A03: focused section selection must keep technical tokens, reject substrings,
    // and survive a UTF-16 cut inside the ranking window.
    private static void AssertAuditFocusCases(Action<string, bool> assert)
    {
        const string languages = """
            # Languages

            ## C

            The C section has enough body text to look like an answer.

            ## C++

            The C++ section has enough body text to look like an answer.

            ## C#

            The C# section has enough body text to look like an answer.
            """;
        var languagesIndex = SectionIndex.Build(languages);
        var cpp = SectionRanker.Select(languagesIndex, "C++");
        var csharp = SectionRanker.Select(languagesIndex, "C#");
        assert("A01 C++ selects the C++ heading", cpp.Section?.Heading == "C++");
        assert("A01 C# selects the C# heading", csharp.Section?.Heading == "C#");
        assert("A01 C++ is not an exact hit on C", cpp.Section?.Heading != "C");
        assert("A01 C# is not an exact hit on C", csharp.Section?.Heading != "C");

        const string languagesReversed = """
            # Languages

            ## C++

            The C++ section has enough body text to look like an answer.

            ## C

            The C section has enough body text to look like an answer.
            """;
        var cppReversed = SectionRanker.Select(SectionIndex.Build(languagesReversed), "C++");
        assert("A01 C++ selection does not depend on heading order", cppReversed.Section?.Heading == "C++");

        const string capitalOnly = """
            # Docs

            ## Capital

            Capital city notes with enough body text to look like an answer.
            """;
        var apiOnCapital = SectionRanker.Select(SectionIndex.Build(capitalOnly), "API");
        assert(
            "A01 API does not Hit a Capital heading",
            apiOnCapital.Status != FocusMatchStatus.Hit || apiOnCapital.Section?.Heading != "Capital");

        const string cottageOnly = """
            # Places

            ## Коттедж

            Описание коттеджа у озера с достаточным текстом ответа.
            """;
        var catOnCottage = SectionRanker.Select(SectionIndex.Build(cottageOnly), "кот");
        assert(
            "A01 кот does not Hit a Коттедж heading",
            catOnCottage.Status != FocusMatchStatus.Hit || catOnCottage.Section?.Heading != "Коттедж");

        var early = "## Guide\n\nneedle " + new string('x', 3000);
        var late = "## Guide\n\n" + new string('x', 3000) + " needle lives at the end of this guide.";
        var earlySelect = SectionRanker.Select(SectionIndex.Build(early), "needle");
        var lateSelect = TrySelect(late, "needle");
        assert("A02 early needle still selects Guide", earlySelect.Section?.Heading == "Guide");
        assert("A02 late needle is not a miss", lateSelect.Selection?.Status != FocusMatchStatus.Miss && lateSelect.Selection?.Section is not null);
        var lateAssess = MaterializationAssessmentEvaluator.Evaluate(late, late, "needle", null, truncated: false);
        assert("A02 late needle is not source_missing", lateAssess.IncompleteReason != "source_missing");

        var unicode = "## Guide\n\n" + new string('x', 2047) + "😀 needle";
        var unicodeSelect = TrySelect(unicode, "needle");
        assert("A03 ranking survives a surrogate at the 2048 window", unicodeSelect.Error is null);

        const string fenced = """
            ## Install

            ```sh
            # Reset
            echo ok
            ```

            Run the installer.
            """;
        var fenceIndex = SectionIndex.Build(fenced);
        assert("A07 fenced comment is not a section", fenceIndex.Sections.All(section => section.Heading != "Reset"));
        var reset = SectionRanker.Select(fenceIndex, "Reset");
        assert("A07 Reset does not Hit a fenced comment", reset.Section?.Heading != "Reset");

        const string anchors = """
            ## Setup

            First setup body with enough text.

            ## Setup

            Second setup body with enough text.

            ## Other {#setup-2}

            Other body with enough text.
            """;
        var anchorIndex = SectionIndex.Build(anchors);
        var other = anchorIndex.Sections.First(section => section.Heading == "Other");
        assert("A08 explicit setup-2 stays on Other", other.AnchorIds.Contains("setup-2"));
        assert(
            "A08 generated anchors stay unique",
            anchorIndex.Sections.SelectMany(section => section.AnchorIds).Distinct(StringComparer.Ordinal).Count()
            == anchorIndex.Sections.SelectMany(section => section.AnchorIds).Count());
        var fragment = SectionRanker.Select(anchorIndex, null, "setup-2");
        assert("A08 fragment setup-2 selects Other", fragment.Section?.Heading == "Other");

        assert("A13 API does not match Capital", !FocusMatcher.Matches("Capital city notes", "API"));
        assert("A13 API matches REST API", FocusMatcher.Matches("REST API surface", "API"));
        assert("A13 кот does not match Коттедж", !FocusMatcher.Matches("Описание коттеджа", "кот"));

        assert("A14 exact heading uses the exact tier", cpp.Status == FocusMatchStatus.Hit && cpp.Confidence == 0.97);
        assert(
            "A14 substring heading is not an exact-tier hit",
            apiOnCapital.Status != FocusMatchStatus.Hit && apiOnCapital.Confidence != 0.95);
        assert(
            "A14 body-only needle uses the weak tier",
            earlySelect.Status == FocusMatchStatus.Weak && earlySelect.Confidence == 0.60);
    }

    private static (FocusSelection? Selection, Exception? Error) TrySelect(string markdown, string query)
    {
        try
        {
            return (SectionRanker.Select(SectionIndex.Build(markdown), query), null);
        }
        catch (Exception ex)
        {
            return (null, ex);
        }
    }

}
