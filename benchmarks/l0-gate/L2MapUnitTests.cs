using System.Net;
using System.Net.Http.Headers;
using System.Text;
using OccamMcp.Core.Compile;
using OccamMcp.Core.Probe;
using OccamMcp.Core.Services;
using OccamMcp.Core.Tools;

namespace OccamMcp.L0Gate;

internal static class L2MapUnitTests
{
    public static void Run(Action<string, bool> assert)
    {
        assert("map max_links cap", MapService.MaxLinksCap == 64);
        assert("map default max_links", MapService.DefaultMaxLinks == 32);
        assert("map source homepage", MapService.NormalizeSource("") == "homepage");
        assert("map source sitemap", MapService.NormalizeSource("sitemap") == "sitemap");
        assert("map source robots", MapService.NormalizeSource("robots") == "robots");
        assert("map source browser_nav rejected", MapService.NormalizeSource("browser_nav") == "invalid_source");
        assert("map source all rejected", MapService.NormalizeSource("all") == "invalid_source");

        var html = """
            <html><body>
            <a href="/docs/start">Start</a>
            <a href="https://other.example.com/x">External</a>
            <a href="/static/app.js">Script</a>
            </body></html>
            """;
        var mapped = HtmlLinkExtractor.Extract(html, "https://example.com/home", maxLinks: 10, sameDomainOnly: true);
        assert("map html keeps in-domain", mapped.Any(link => link.Path == "/docs/start"));
        assert("map html drops external", mapped.All(link => link.Url.Contains("example.com", StringComparison.OrdinalIgnoreCase)));
        assert("map html link count", mapped.Count == 2);
        assert("map html start title", mapped.Any(link => link.Path == "/docs/start" && link.Title == "Start"));
        assert("map html script path", mapped.Any(link => link.Path == "/static/app.js" && link.Title == "Script"));

        assert("map html empty", HtmlLinkExtractor.Extract("", "https://example.com/").Count == 0);
        assert("map html whitespace only", HtmlLinkExtractor.Extract("   \n", "https://example.com/").Count == 0);
        assert("map html invalid base", HtmlLinkExtractor.Extract("<a href='/x'>X</a>", "not-a-url").Count == 0);

        var nginxHtml = """
            <html><body>
            <a href="/en/docs/">Documentation</a>
            <a href="/en/docs/ngx_core_module.html">Core module</a>
            <a href="/en/docs/http/ngx_http_core_module.html">HTTP core</a>
            <a href="javascript:void(0)">Skip</a>
            <a href="https://external.example.org/x">External</a>
            <a href="/en/CHANGES">Changes</a>
            </body></html>
            """;
        var nginxLinks = HtmlLinkExtractor.Extract(
            nginxHtml,
            "https://nginx.org/en/docs/",
            maxLinks: 32,
            sameDomainOnly: true);
        assert("map nginx snippet count", nginxLinks.Count == 4);
        assert(
            "map nginx snippet http core",
            nginxLinks.Any(link =>
                link.Path == "/en/docs/http/ngx_http_core_module.html"
                && link.Title == "HTTP core"));
        assert(
            "map nginx snippet drops js",
            nginxLinks.All(link => !link.Url.Contains("javascript:", StringComparison.OrdinalIgnoreCase)));
        assert(
            "map nginx snippet drops external",
            nginxLinks.All(link => link.Url.Contains("nginx.org", StringComparison.OrdinalIgnoreCase)));

        var robotsFixture = """
            User-agent: *
            Sitemap: https://docs.example.com/sitemap.xml
            Sitemap: https://cdn.example.com/other-sitemap.xml
            """;
        var robotsBase = new Uri("https://docs.example.com/");
        var robotsSitemaps = SitemapDiscovery.ParseRobotsSitemapUrls(robotsFixture, robotsBase);
        assert("map robots sitemap parse count", robotsSitemaps.Count == 2);
        assert("map robots sitemap in-domain", robotsSitemaps[0].Contains("docs.example.com", StringComparison.Ordinal));

        var sitemapFixture = """
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
              <url><loc>https://docs.example.com/core/adaptive-crawling/</loc></url>
              <url><loc>https://docs.example.com/advanced/multi-url-crawling/</loc></url>
              <url><loc>https://docs.example.com/static/app.js</loc></url>
              <url><loc>https://docs.example.com/assets/logo.png</loc></url>
              <url><loc>https://other.example.com/external/</loc></url>
            </urlset>
            """;
        var sitemapLinks = SitemapDiscovery.ParseSitemapXml(sitemapFixture, robotsBase, maxLinks: 20, sameDomainOnly: true);
        assert("map sitemap xml parse count", sitemapLinks.Count == 4);
        assert(
            "map sitemap xml keeps docs path",
            sitemapLinks.Any(link => link.Path.Contains("adaptive-crawling", StringComparison.Ordinal)));
        assert(
            "map filter drops js asset",
            MapLinkFilter.IsNonsense("https://docs.example.com/static/app.js", "/static/app.js"));
        assert(
            "map filter drops png asset",
            MapLinkFilter.IsNonsense("https://docs.example.com/assets/logo.png", "/assets/logo.png"));
        assert(
            "map filter keeps docs page",
            !MapLinkFilter.IsNonsense("https://docs.example.com/core/adaptive-crawling/", "/core/adaptive-crawling/"));
        assert(
            "map filter drops nginx CHANGES",
            MapLinkFilter.IsNonsense("http://nginx.org/en/CHANGES", "/en/CHANGES"));
        assert(
            "map filter drops nginx CHANGES version",
            MapLinkFilter.IsNonsense("http://nginx.org/en/CHANGES-1.24", "/en/CHANGES-1.24"));
        assert(
            "map filter keeps nginx docs module",
            !MapLinkFilter.IsNonsense(
                "http://nginx.org/en/docs/http/ngx_http_core_module.html",
                "/en/docs/http/ngx_http_core_module.html"));
        assert(
            "map filter keeps nginx contributing_changes",
            !MapLinkFilter.IsNonsense(
                "http://nginx.org/en/docs/contributing_changes.html",
                "/en/docs/contributing_changes.html"));
        assert("map soft404 title", MapSoft404Filter.LooksLikeSoft404("/missing/", "404 Not Found"));
        assert(
            "map filter keeps urllib.error URLError title",
            !MapLinkFilter.IsNonsense(
                "https://docs.python.org/3/library/urllib.error.html",
                "/3/library/urllib.error.html",
                "URLError"));
        assert(
            "map soft404 keeps URLError title",
            !MapSoft404Filter.LooksLikeSoft404("/3/library/urllib.error.html", "URLError"));
        assert(
            "map soft404 still drops Error title",
            MapSoft404Filter.LooksLikeSoft404("/missing/", "Error"));
        assert(
            "map link ranker prefers query",
            MapLinkRanker.Rank(
                [
                    new MappedLink("https://docs.example.com/privacy/", "Privacy", "/privacy/"),
                    new MappedLink("https://docs.example.com/core/adaptive-crawling/", "Adaptive Crawling", "/core/adaptive-crawling/"),
                ],
                "adaptive crawling",
                1)[0].Path.Contains("adaptive", StringComparison.OrdinalIgnoreCase));
        assert(
            "crawl seed path keeps library child",
            OccamMcp.Core.Crawl.CrawlService.SharesSeedPath(
                "https://docs.python.org/3/library/",
                "https://docs.python.org/3/library/http.client.html"));
        assert(
            "crawl seed path rejects version root",
            !OccamMcp.Core.Crawl.CrawlService.SharesSeedPath(
                "https://docs.python.org/3/library/",
                "https://docs.python.org/3.12/"));
        assert(
            "crawl focus term matches http module path",
            OccamMcp.Core.Crawl.CrawlService.PathContainsFocusTerm(
                "https://docs.python.org/3/library/http.client.html",
                "http"));
        assert(
            "crawl focus term misses related urllib path",
            !OccamMcp.Core.Crawl.CrawlService.PathContainsFocusTerm(
                "https://docs.python.org/3/library/urllib.request.html",
                "http"));
        assert(
            "crawl focus stem matches Caching path",
            OccamMcp.Core.Crawl.CrawlService.PathContainsFocusTerm(
                "https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching",
                "cache"));
        assert(
            "map path stem matches cache to Caching",
            SitemapDiscovery.PathMatchesFocus(
                "/en-US/docs/Web/HTTP/Guides/Caching",
                ["cache"]));
        assert(
            "map ranker prefers Caching over unrelated page",
            MapLinkRanker.Rank(
                [
                    new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/CORS", "CORS", "/en-US/docs/Web/HTTP/Guides/CORS"),
                    new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching", "HTTP caching", "/en-US/docs/Web/HTTP/Guides/Caching"),
                ],
                "cache",
                1)[0].Path.Contains("Caching", StringComparison.Ordinal));
        var seedPreferred = MapService.PreferSeedPath(
            [
                new MappedLink("https://developer.mozilla.org/en-US/docs/Glossary/Cache", "Cache", "/en-US/docs/Glossary/Cache"),
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching", "HTTP caching", "/en-US/docs/Web/HTTP/Guides/Caching"),
            ],
            "https://developer.mozilla.org/en-US/docs/Web/HTTP");
        assert(
            "map focused rank prefers seed-path cache guide",
            seedPreferred[0].Path.Contains("/Web/HTTP/Guides/Caching", StringComparison.Ordinal));
        var mergedBlog = MapLinkMerge.Deduplicate(
            [
                new MappedLink("https://blog.example.com/2026/05/25/cve-2026-5222/", null, "/2026/05/25/cve-2026-5222/"),
                new MappedLink("https://Blog.example.com/2026/05/25/cve-2026-5222#comments", "Security Advisory for Cargo (CVE-2026-5222)", "/2026/05/25/cve-2026-5222"),
            ],
            laterWinsMetadata: true);
        assert(
            "map merge keeps seed title over empty sitemap record",
            mergedBlog.Count == 1
            && mergedBlog[0].Title == "Security Advisory for Cargo (CVE-2026-5222)"
            && mergedBlog[0].Url.Contains("cve-2026-5222", StringComparison.Ordinal));
        var sitemapDupes = Enumerable.Range(1, 7)
            .Select(i => new MappedLink($"https://blog.example.com/security-advisory-{i}/", null, $"/security-advisory-{i}/"))
            .ToList();
        var seedDupes = sitemapDupes
            .Select(link => link with { Title = "Security advisory" })
            .Concat(
            [
                new MappedLink("https://blog.example.com/2026/05/25/cve-2026-5222/", "Security Advisory for Cargo (CVE-2026-5222)", "/2026/05/25/cve-2026-5222/"),
                new MappedLink("https://blog.example.com/2026/05/25/cve-2026-5223/", "Security Advisory for Cargo (CVE-2026-5223)", "/2026/05/25/cve-2026-5223/"),
            ])
            .ToList();
        var mergedQueue = MapLinkMerge.Deduplicate([.. sitemapDupes, .. seedDupes], laterWinsMetadata: true);
        assert(
            "map merge does not let sitemap duplicates shrink the unique pool",
            mergedQueue.Count == 9
            && mergedQueue.Any(link => link.Path.Contains("cve-2026-5222", StringComparison.Ordinal))
            && mergedQueue.Any(link => link.Path.Contains("cve-2026-5223", StringComparison.Ordinal)));
        var seedKeys = seedDupes
            .Select(link => MapLinkMerge.CanonicalKey(link.Url))
            .Append(MapLinkMerge.CanonicalKey("https://blog.example.com/2026/08/20/supply-chain/"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rankedBlog = MapService.OrderFocusedLinks(
            [
                new MappedLink("https://blog.example.com/2014/09/15/Rust-1.0/", null, "/2014/09/15/Rust-1.0/"),
                new MappedLink("https://blog.example.com/2026/08/20/supply-chain/", "Supply chain attack", "/2026/08/20/supply-chain/"),
                new MappedLink("https://blog.example.com/2026/05/25/cve-2026-5222/", "Security Advisory for Cargo (CVE-2026-5222)", "/2026/05/25/cve-2026-5222/"),
            ],
            "security",
            seedKeys);
        assert(
            "map focus rank keeps titled security post ahead of mute sitemap backfill",
            rankedBlog[0].Path.Contains("cve-2026-5222", StringComparison.Ordinal)
            && rankedBlog[^1].Path.Contains("Rust-1.0", StringComparison.Ordinal));
        var tiedBlog = MapLinkRanker.Rank(
            [
                new MappedLink("https://blog.example.com/2026/08/20/recent-post/", "Recent post", "/2026/08/20/recent-post/"),
                new MappedLink("https://blog.example.com/2014/09/15/older-post/", "Older post", "/2014/09/15/older-post/"),
            ],
            "security",
            maxLinks: 2);
        assert(
            "map focus rank keeps discovery order when scores tie",
            tiedBlog.Count == 2
            && tiedBlog[0].Path.Contains("recent-post", StringComparison.Ordinal)
            && tiedBlog[1].Path.Contains("older-post", StringComparison.Ordinal));
        var tiedBook = MapLinkRanker.Rank(
            [
                new MappedLink("https://doc.example.com/book/ch04-01-what-is-ownership.html", "What is Ownership?", "/book/ch04-01-what-is-ownership.html"),
                new MappedLink("https://doc.example.com/book/ch00-00-introduction.html", "Introduction", "/book/ch00-00-introduction.html"),
                new MappedLink("https://doc.example.com/book/appendix-00.html", "Appendix", "/book/appendix-00.html"),
            ],
            "ownership",
            maxLinks: 3);
        assert(
            "map focus rank keeps a book TOC ahead of an appendix on a score tie",
            tiedBook.Count == 3
            && tiedBook[0].Path.Contains("ch04-01-what-is-ownership", StringComparison.Ordinal)
            && tiedBook[1].Path.Contains("ch00-00-introduction", StringComparison.Ordinal)
            && tiedBook[2].Path.Contains("appendix-00", StringComparison.Ordinal));
        var mdnHubs = OccamMcp.Core.Crawl.CrawlService.SelectCrawlExpandHubs(
            [
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/API/Cache", "Cache", "/en-US/docs/Web/API/Cache"),
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching", "HTTP caching", "/en-US/docs/Web/HTTP/Guides/Caching"),
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Reference/Headers/Cache-Control", "Cache-Control", "/en-US/docs/Web/HTTP/Reference/Headers/Cache-Control"),
            ],
            [],
            [],
            "https://developer.mozilla.org/en-US/docs/Web/HTTP",
            2);
        assert(
            "crawl expand prefers seed-path caching guide over Cache API",
            mdnHubs.Count == 2
            && mdnHubs.All(link => link.Path.Contains("/Web/HTTP/", StringComparison.Ordinal)));
        var rustHubs = OccamMcp.Core.Crawl.CrawlService.SelectCrawlExpandHubs(
            [
                new MappedLink("https://doc.rust-lang.org/book/ch04-01-what-is-ownership.html", "What is Ownership?", "/book/ch04-01-what-is-ownership.html"),
            ],
            [],
            [
                new MappedLink("https://doc.rust-lang.org/book/ch04-01-what-is-ownership.html", "What is Ownership?", "/book/ch04-01-what-is-ownership.html"),
                new MappedLink("https://doc.rust-lang.org/book/ch04-02-references-and-borrowing.html", "References and Borrowing", "/book/ch04-02-references-and-borrowing.html"),
                new MappedLink("https://doc.rust-lang.org/book/ch04-03-slices.html", "The Slice Type", "/book/ch04-03-slices.html"),
            ],
            "https://doc.rust-lang.org/book/",
            3);
        assert(
            "crawl expand keeps the ownership seed-path hit",
            rustHubs.Any(link => link.Path.Contains("ch04-01-what-is-ownership", StringComparison.Ordinal)));
        var secondHop = OccamMcp.Core.Crawl.CrawlService.SelectSecondHopHubs(
            [
                new MappedLink("https://docs.python.org/3/library/enum.html", "enum", "/library/enum.html"),
                new MappedLink("https://docs.python.org/3/library/os.html", "os", "/library/os.html"),
                new MappedLink("https://docs.python.org/3/library/urllib.request.html", "urllib.request", "/library/urllib.request.html"),
            ],
            [
                new MappedLink("https://docs.python.org/3/library/urllib.request.html", "urllib.request", "/library/urllib.request.html"),
                new MappedLink("https://docs.python.org/3/library/urllib.parse.html", "urllib.parse", "/library/urllib.parse.html"),
            ],
            "http",
            1);
        assert(
            "crawl second hop prefers urllib module cluster",
            secondHop.Count == 1 && secondHop[0].Path.Contains("urllib.request", StringComparison.Ordinal));
        var mainFirst = HtmlLinkExtractor.ExtractMainFirst(
            """
            <html><body>
            <nav><a href="/nav/chrome">Chrome</a></nav>
            <main>
              <a href="/en-US/docs/Web/HTTP/Reference/Headers/Cache-Control">Cache-Control</a>
              <a href="/en-US/docs/Web/HTTP/Reference/Headers/ETag">ETag</a>
            </main>
            </body></html>
            """,
            "https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching",
            maxLinks: 2,
            sameDomainOnly: true);
        assert(
            "map main-first extract keeps article ETag ahead of chrome",
            mainFirst.Count == 2
            && mainFirst[0].Path.Contains("Cache-Control", StringComparison.Ordinal)
            && mainFirst[1].Path.Contains("ETag", StringComparison.Ordinal));
        var closedMain = HtmlLinkExtractor.ExtractMainFirst(
            """
            <html><body>
            <main>
              <a href="/docs/Headers/ETag">ETag</a>
            </main>
            <aside><a href="/docs/Guides/CORS">CORS</a></aside>
            </body></html>
            """,
            "https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching",
            maxLinks: 1,
            sameDomainOnly: true);
        assert(
            "map main slice stops before the sidebar",
            closedMain.Count == 1 && closedMain[0].Path.Contains("ETag", StringComparison.Ordinal));
        var urllibErrorLinks = HtmlLinkExtractor.Extract(
            """<p>Raises <a class="reference internal" href="urllib.error.html#urllib.error.URLError" title="urllib.error.URLError"><code class="xref py py-exc docutils literal notranslate"><span class="pre">URLError</span></code></a> on protocol errors.</p>""",
            "https://docs.python.org/3/library/urllib.request.html",
            maxLinks: 8,
            sameDomainOnly: true);
        assert(
            "map extracts urllib.error fragment link",
            urllibErrorLinks.Any(link => link.Path.Contains("urllib.error", StringComparison.Ordinal)));
        assert(
            "map mentioned lifetime stem matches lifetime path",
            FocusMatcher.PathTermEquals("lifetime", "lifetimes"));
        var hitPageLinks = MapLinkRanker.Rank(
            [
                new MappedLink(
                    "https://docs.python.org/3/library/email.compat32-message.html",
                    "email.compat32-message",
                    "/library/email.compat32-message.html"),
                new MappedLink(
                    "https://docs.python.org/3/library/urllib.request.html",
                    "urllib.request",
                    "/library/urllib.request.html",
                    Context: "See also the HTTP client in urllib.request."),
                new MappedLink(
                    "https://docs.python.org/3/library/io.html",
                    "io",
                    "/library/io.html"),
            ],
            "http",
            3);
        assert(
            "map hit-page rank keeps related urllib ahead of unrelated pages",
            hitPageLinks[0].Path.Contains("urllib.request", StringComparison.Ordinal));
        assert(
            "map link ranker always reorders (count ≤ max)",
            MapLinkRanker.Rank(
                [
                    new MappedLink("https://docs.example.com/v/3.12/", "Release 3.12", "/v/3.12/"),
                    new MappedLink("https://docs.example.com/library/asyncio/", "asyncio", "/library/asyncio/"),
                ],
                "asyncio",
                10)[0].Path.Contains("asyncio", StringComparison.OrdinalIgnoreCase));

        var partialResponse = OccamMapResponseMapper.MapSuccess(new MapAnalysis
        {
            Ok = true,
            Url = "https://docs.example.com/",
            FinalUrl = "https://docs.example.com/",
            Source = "sitemap",
            Links = [new MappedLink("https://docs.example.com/a", null, "/a")],
            LinkCount = 1,
            Partial = true,
        });
        assert("map partial success is explicit", partialResponse.Partial);
        assert("map partial success warns agent", partialResponse.AgentHints.Warnings.Length == 1);

        var lateMatchPool = Enumerable.Range(1, 40)
            .Select(i => new MappedLink($"https://docs.example.com/guide/{i}", null, $"/guide/{i}"))
            .Append(new MappedLink(
                "https://docs.example.com/library/http.client.html",
                null,
                "/library/http.client.html"))
            .ToList();
        var focusedPool = SitemapDiscovery.SelectFocusCandidates(lateMatchPool, "http");
        assert(
            "map sitemap focus keeps late path match",
            focusedPool.Any(link => link.Path.Contains("http.client", StringComparison.Ordinal)));
        assert(
            "map sitemap focus keeps unmatched prefix only as backfill",
            focusedPool[0].Path.Contains("http.client", StringComparison.Ordinal)
            && focusedPool.Count > 1
            && focusedPool.Skip(1).All(link => !link.Path.Contains("http.client", StringComparison.Ordinal)));

        var hubs = MapService.SelectExpansionHubs(
            [
                new MappedLink("https://doc.rust-lang.org/book/print.html", "print", "/book/print.html"),
                new MappedLink("https://doc.rust-lang.org/book/foreword.html", "foreword", "/book/foreword.html"),
            ],
            "ownership",
            1);
        assert("map print page is a contents hub", hubs.Count == 1 && hubs[0].Path.EndsWith("/print.html", StringComparison.Ordinal));
        var rfcHubs = MapService.SelectExpansionHubs(
            [
                new MappedLink("https://www.rfc-editor.org/about/contact/", "Contact", "/about/contact/"),
                new MappedLink("https://www.rfc-editor.org/about/rfc-editor/", "About RFC Editor", "/about/rfc-editor/"),
                new MappedLink("https://www.rfc-editor.org/std-index/", "Browse all STDs (Internet Standards)", "/std-index/"),
                new MappedLink("https://www.rfc-editor.org/rfc-index/", "Browse all RFCs", "/rfc-index/"),
            ],
            "HTTP",
            2);
        assert(
            "map expansion prefers RFC index hubs over about pages",
            rfcHubs.Count == 2
            && rfcHubs.All(link => link.Path.Contains("index", StringComparison.OrdinalIgnoreCase)));
        var rfcHome = new MappedLink[]
        {
            new("https://www.rfc-editor.org/authors/rfc-style-guide/", "Style Guide", "/authors/rfc-style-guide/"),
            new("https://www.rfc-editor.org/about/contact/", "Contact", "/about/contact/"),
            new("https://www.rfc-editor.org/std-index/", "Browse all STDs (Internet Standards)", "/std-index/"),
            new("https://www.rfc-editor.org/rfc-index/", "Browse all RFCs", "/rfc-index/"),
        };
        assert(
            "map HTTP focus is not a strong hit on untitled RFC directory pages",
            !MapLinkRanker.HasStrongHit(MapLinkRanker.RankScored(rfcHome, "HTTP")));
        var chapterSiblings = OccamMcp.Core.Crawl.CrawlService.SelectChapterSiblings(
            [
                new MappedLink("https://doc.rust-lang.org/book/ch04-01-what-is-ownership.html", "What is Ownership?", "/book/ch04-01-what-is-ownership.html"),
                new MappedLink("https://doc.rust-lang.org/book/ch04-03-slices.html", "The Slice Type", "/book/ch04-03-slices.html"),
                new MappedLink("https://doc.rust-lang.org/book/ch10-03-lifetime-syntax.html", "Validating References with Lifetimes", "/book/ch10-03-lifetime-syntax.html"),
            ],
            [
                new MappedLink("https://doc.rust-lang.org/book/ch04-01-what-is-ownership.html", "What is Ownership?", "/book/ch04-01-what-is-ownership.html"),
            ]);
        assert(
            "crawl keeps same-chapter slices beside an ownership hit",
            chapterSiblings.Any(link => link.Path.Contains("ch04-03-slices", StringComparison.Ordinal))
            && chapterSiblings.All(link => !link.Path.Contains("ch10-03-lifetime", StringComparison.Ordinal)));
        var ownershipHits = new[]
        {
            new MappedLink("https://doc.rust-lang.org/book/ch04-01-what-is-ownership.html", "What is Ownership?", "/book/ch04-01-what-is-ownership.html"),
        };
        var ownershipWindow = OccamMcp.Core.Crawl.CrawlService.OrderFocusedCrawlCandidates(
            ownershipHits,
            chapterSiblings,
            [],
            [],
            [],
            "https://doc.rust-lang.org/book/");
        assert(
            "focused crawl with a hit keeps chapter siblings and drops unmatched filler",
            ownershipWindow.Any(link => link.Path.Contains("ch04-01-what-is-ownership", StringComparison.Ordinal))
            && ownershipWindow.Any(link => link.Path.Contains("ch04-03-slices", StringComparison.Ordinal))
            && ownershipWindow.All(link => !link.Path.Contains("ch01-01-installation", StringComparison.Ordinal)));
        var mdnQueue = OccamMcp.Core.Crawl.CrawlService.OrderFocusedCrawlCandidates(
            [
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching", "HTTP caching", "/en-US/docs/Web/HTTP/Guides/Caching"),
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Reference/Headers/Cache-Control", "Cache-Control", "/en-US/docs/Web/HTTP/Reference/Headers/Cache-Control"),
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/API/Cache", "Cache", "/en-US/docs/Web/API/Cache"),
                new MappedLink("https://developer.mozilla.org/en-US/docs/Glossary/Cache", "Cache", "/en-US/docs/Glossary/Cache"),
            ],
            [],
            [
                new MappedLink("https://developer.mozilla.org/en-US/docs/Web/HTTP/Reference/Headers/ETag", "ETag", "/en-US/docs/Web/HTTP/Reference/Headers/ETag"),
            ],
            [],
            [],
            "https://developer.mozilla.org/en-US/docs/Web/HTTP");
        assert(
            "crawl queue keeps HTTP cache headers ahead of Cache API",
            mdnQueue.FindIndex(link => link.Path.Contains("/Headers/ETag", StringComparison.Ordinal))
            < mdnQueue.FindIndex(link => link.Path.Contains("/Web/API/Cache", StringComparison.Ordinal))
            && mdnQueue[0].Path.Contains("/Guides/Caching", StringComparison.Ordinal));
        assert(
            "section seed with a path hit stays on that path",
            OccamMcp.Core.Crawl.CrawlService.HasBoundedSeedPath("https://developer.mozilla.org/en-US/docs/Web/HTTP")
            && OccamMcp.Core.Crawl.CrawlService.SharesSeedPath(
                "https://developer.mozilla.org/en-US/docs/Web/HTTP",
                "https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Caching")
            && !OccamMcp.Core.Crawl.CrawlService.SharesSeedPath(
                "https://developer.mozilla.org/en-US/docs/Web/HTTP",
                "https://developer.mozilla.org/en-US/docs/Web/API/Cache"));
        var rootQueue = OccamMcp.Core.Crawl.CrawlService.OrderFocusedCrawlCandidates(
            [
                new MappedLink("https://www.rfc-editor.org/info/rfc9110/", "HTTP Semantics", "/info/rfc9110/"),
            ],
            [],
            [],
            [
                new MappedLink("https://www.rfc-editor.org/subjects/http/", "HTTP", "/subjects/http/"),
            ],
            [],
            "https://www.rfc-editor.org/");
        assert(
            "crawl queue keeps focus hits first on a site-root seed",
            rootQueue[0].Path.Contains("rfc9110", StringComparison.Ordinal));
        var frameLinks = HtmlLinkExtractor.ExtractFrameSources(
            """<noscript><iframe class="sidebar-iframe-outer" src="toc.html"></iframe></noscript>""",
            "https://doc.rust-lang.org/book/",
            sameDomainOnly: true);
        assert(
            "map reads noscript toc iframe",
            frameLinks.Count == 1 && frameLinks[0].Url == "https://doc.rust-lang.org/book/toc.html");

        var fetcher = new HttpProbeFetcher(new MapTestHttpClientFactory(request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            return path switch
            {
                "/robots.txt" => MapXmlResponse("Sitemap: https://docs.example.com/sitemap.xml", "text/plain"),
                "/sitemap.xml" => MapXmlResponse(
                    "<sitemapindex><sitemap><loc>https://docs.example.com/sitemap-1.xml</loc></sitemap><sitemap><loc>https://docs.example.com/sitemap-2.xml</loc></sitemap></sitemapindex>",
                    "application/xml"),
                "/sitemap-1.xml" => MapXmlResponse(
                    "<urlset>" + string.Concat(Enumerable.Range(1, 12).Select(i => $"<url><loc>https://docs.example.com/about/{i}</loc></url>")) + "</urlset>",
                    "application/xml"),
                "/sitemap-2.xml" => MapXmlResponse(
                    "<urlset><url><loc>https://docs.example.com/docs/Web/HTTP/Guides/Caching</loc></url></urlset>",
                    "application/xml"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }));
        var discovered = SitemapDiscovery.DiscoverAsync(
            fetcher,
            "https://docs.example.com/",
            maxLinks: 8,
            sameDomainOnly: true,
            timeoutMs: 5_000,
            robotsOnly: false,
            focusQuery: "cache").GetAwaiter().GetResult();
        assert(
            "map sitemap index keeps focus hit from later file",
            discovered.Links.Any(link => link.Path.Contains("Caching", StringComparison.OrdinalIgnoreCase)));

        assert(
            "crawl title match keeps HTTP RFC catalog entry",
            OccamMcp.Core.Crawl.CrawlService.LinkMatchesFocus(
                new MappedLink("https://www.rfc-editor.org/rfc/rfc9110", "HTTP Semantics", "/rfc/rfc9110"),
                "HTTP"));
        var localeOrdered = SitemapDiscovery.PreferSeedLocale(
            [
                "https://developer.mozilla.org/sitemaps/es/sitemap.xml.gz",
                "https://developer.mozilla.org/sitemaps/en-us/sitemap.xml.gz",
            ],
            new Uri("https://developer.mozilla.org/en-US/docs/Web/HTTP"));
        assert(
            "map sitemap index prefers seed locale",
            localeOrdered[0].Contains("/en-us/", StringComparison.OrdinalIgnoreCase));
        var moduleOrdered = MapService.PreferModuleSiblings(
            [
                new MappedLink("https://docs.python.org/3/library/io.html", "io", "/library/io.html"),
                new MappedLink("https://docs.python.org/3/library/urllib.error.html", "urllib.error", "/library/urllib.error.html"),
            ],
            "/library/urllib.request.html");
        assert(
            "map expand prefers urllib sibling of urllib.request",
            moduleOrdered[0].Path.Contains("urllib.error", StringComparison.Ordinal));

        AssertCrawlParallelism(assert);
        CrawlIdentityUnitTests.Run(assert);
    }

    private static void AssertCrawlParallelism(Action<string, bool> assert)
    {
        var savedParallel = Environment.GetEnvironmentVariable("OCCAM_CRAWL_PARALLEL");
        var savedMax = Environment.GetEnvironmentVariable("OCCAM_CRAWL_MAX_PARALLEL");
        try
        {
            Environment.SetEnvironmentVariable("OCCAM_CRAWL_PARALLEL", null);
            Environment.SetEnvironmentVariable("OCCAM_CRAWL_MAX_PARALLEL", null);
            assert(
                "crawl http default parallel is 4",
                OccamMcp.Core.Crawl.CrawlParallelism.ResolveMaxParallel(
                    OccamMcp.Core.Routing.OccamBackendPolicy.Http, 8) == 4);
            Environment.SetEnvironmentVariable("OCCAM_CRAWL_PARALLEL", "0");
            assert(
                "crawl parallel off is serial",
                OccamMcp.Core.Crawl.CrawlParallelism.ResolveMaxParallel(
                    OccamMcp.Core.Routing.OccamBackendPolicy.Http, 8) == 1);
            Environment.SetEnvironmentVariable("OCCAM_CRAWL_PARALLEL", null);
            Environment.SetEnvironmentVariable("OCCAM_CRAWL_MAX_PARALLEL", "2");
            assert(
                "crawl max parallel env clamps to configured value",
                OccamMcp.Core.Crawl.CrawlParallelism.ResolveMaxParallel(
                    OccamMcp.Core.Routing.OccamBackendPolicy.Http, 8) == 2);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OCCAM_CRAWL_PARALLEL", savedParallel);
            Environment.SetEnvironmentVariable("OCCAM_CRAWL_MAX_PARALLEL", savedMax);
        }
    }

    private static HttpResponseMessage MapXmlResponse(string body, string contentType)
    {
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed class MapTestHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new MapTestHandler(responseFactory), disposeHandler: false);
    }

    private sealed class MapTestHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => Task.FromResult(responseFactory(request));
    }
}
