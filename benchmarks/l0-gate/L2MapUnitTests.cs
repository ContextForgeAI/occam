using System.Net;
using System.Net.Http.Headers;
using System.Text;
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
        assert("map sitemap focus drops unmatched prefix", focusedPool.Count == 1);

        var hubs = MapService.SelectExpansionHubs(
            [
                new MappedLink("https://doc.rust-lang.org/book/print.html", "print", "/book/print.html"),
                new MappedLink("https://doc.rust-lang.org/book/foreword.html", "foreword", "/book/foreword.html"),
            ],
            "ownership",
            1);
        assert("map print page is a contents hub", hubs.Count == 1 && hubs[0].Path.EndsWith("/print.html", StringComparison.Ordinal));
        assert(
            "map print hub resolves sibling toc",
            MapService.TryPrintTocSibling("https://doc.rust-lang.org/book/print.html", out var tocSibling)
            && tocSibling == "https://doc.rust-lang.org/book/toc.html");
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
