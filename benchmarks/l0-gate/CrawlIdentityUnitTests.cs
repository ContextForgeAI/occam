using OccamMcp.Core.Crawl;

namespace OccamMcp.L0Gate;

internal static class CrawlIdentityUnitTests
{
    public static void Run(Action<string, bool> assert)
    {
        assert("crawl title is the leading heading",
            CrawlPageIdentity.ExtractTitle("# HTTP caching\n\nBody") == "HTTP caching");
        assert("crawl title drops markdown markup",
            CrawlPageIdentity.ExtractTitle("# [The `map` **method**](/map)[¶](#map)\n\nBody") == "The map method");
        assert("crawl title keeps a trailing hash in a word",
            CrawlPageIdentity.ExtractTitle("# Guide to C#") == "Guide to C#");
        assert("crawl title skips front matter",
            CrawlPageIdentity.ExtractTitle("---\n# comment\nlayout: doc\n---\n# Install") == "Install");
        assert("crawl title ignores code comments and lower headings",
            CrawlPageIdentity.ExtractTitle("```\n# comment\n```\n## Section") is null);

        var body = Body("alpha", 600);
        var other = Body("omega", 600);
        var page = Id("https://x.example/info/doc7", $"# Key words | Example\n\n{body}");

        assert("crawl dedupe: redirect to the same URL",
            Id("https://x.example/info/doc7/", other).Duplicates(page));
        assert("crawl dedupe: identical text",
            Id("https://x.example/index.html", $"# Key words | Example\n\n{body}").Duplicates(page));
        assert("crawl dedupe: untitled plain-text copy",
            Id("https://x.example/raw/doc7.txt", $"```\n{body.Replace(' ', '\n')}\n```").Duplicates(page));
        assert("crawl dedupe: copy with a shorter title",
            Id("https://x.example/print/doc7", $"# Key words\n\n{body} printed").Duplicates(page));
        assert("crawl dedupe: different text stays",
            !Id("https://x.example/other", $"# Key words | Example\n\n{other}").Duplicates(page));
        assert("crawl dedupe: conflicting titles stay",
            !Id("https://x.example/other", $"# Another topic\n\n{body}").Duplicates(page));
        assert("crawl dedupe: versioned copies stay",
            !Id("https://x.example/v2/guide", $"# Guide\n\n{body} changed")
                .Duplicates(Id("https://x.example/v1/guide", $"# Guide\n\n{body}")));
        assert("crawl dedupe: short near copies stay",
            !Id("https://x.example/b", Body("alpha", 100) + " tail")
                .Duplicates(Id("https://x.example/a", Body("alpha", 100))));
        var large = Body("large", 9000);
        assert("crawl dedupe: large near copy",
            Id("https://x.example/large.txt", large)
                .Duplicates(Id("https://x.example/large", $"# Large\n\n{large}")));

        var pages = CrawlService.DropDuplicates(
        [
            Entry("https://x.example/raw.txt", body),
            (new CrawlPageResult("https://x.example/missing", false, null, null, "http_404", "http", 0, 1), null),
            Entry("https://x.example/doc", $"# Key words\n\n{body}"),
            Entry("https://x.example/other", other),
        ], out var duplicates);
        assert("crawl dedupe keeps the first copy and failures",
            pages.Select(p => p.Url).SequenceEqual(
                ["https://x.example/raw.txt", "https://x.example/missing", "https://x.example/other"]));
        assert("crawl dedupe reports the dropped URL and borrows its title",
            duplicates is [{ Url: "https://x.example/doc", DuplicateOf: "https://x.example/raw.txt" }]
            && pages[0].Title == "Key words");

        assert("crawl title falls back to the document title",
            CrawlPageIdentity.TitleOf("Body only", "  Release   notes ") == "Release notes");
        var shared = CrawlService.DropDuplicates(
        [
            Entry("https://x.example/a", $"# Site\n\n{body}", "Intro | Site"),
            Entry("https://x.example/b", $"# Site\n\n{other}", "FAQ | Site"),
            Entry("https://x.example/c", $"# Site\n\n{large}", "Team | Site"),
        ], out _);
        assert("crawl replaces a shared site-name title with document titles",
            shared.Select(p => p.Title).SequenceEqual(["Intro | Site", "FAQ | Site", "Team | Site"]));
    }

    private static string Body(string seed, int words) =>
        string.Join(' ', Enumerable.Range(0, words).Select(i => $"{seed}{i}"));

    private static CrawlPageIdentity Id(string url, string text) => CrawlPageIdentity.From(url, text);

    private static (CrawlPageResult, CrawlPageIdentity?) Entry(string url, string text, string? documentTitle = null)
    {
        var identity = CrawlPageIdentity.From(url, text, documentTitle);
        return (new CrawlPageResult(url, true, identity.Title, text, null, "http", 10, 1), identity);
    }
}
