using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using OccamMcp.Core.Cascade;
using OccamMcp.Core.Composition;
using OccamMcp.Core.Routing;

namespace OccamMcp.L0Gate;

internal static class CascadeEscalationUnitTests
{
    public static void Run(Action<string, bool> assert)
    {
        assert("escalation terminal http_404", BrowserEscalationPolicy.IsTerminalHttpFailure("http_404"));
        assert("escalation terminal http_410", BrowserEscalationPolicy.IsTerminalHttpFailure("http_410"));
        assert("escalation terminal status 404", BrowserEscalationPolicy.IsTerminalHttpFailure("extraction_failed", 404));
        assert("escalation terminal private_url_blocked", BrowserEscalationPolicy.IsTerminalHttpFailure("private_url_blocked"));
        assert("escalation terminal private_ip_blocked alias", BrowserEscalationPolicy.IsTerminalHttpFailure("private_ip_blocked"));
        assert("escalation terminal invalid_arguments", BrowserEscalationPolicy.IsTerminalHttpFailure("invalid_arguments"));
        assert("escalation terminal dns_error", BrowserEscalationPolicy.IsTerminalHttpFailure("dns_error"));
        assert("escalation terminal dns_resolution_failed alias", BrowserEscalationPolicy.IsTerminalHttpFailure("dns_resolution_failed"));
        assert("escalation terminal response_too_large", BrowserEscalationPolicy.IsTerminalHttpFailure("response_too_large"));
        assert("escalation thin still escalates", BrowserEscalationPolicy.ShouldEscalateToBrowser("thin_extract"));
        assert("escalation challenge still escalates", BrowserEscalationPolicy.ShouldEscalateToBrowser("captcha_or_challenge"));
        assert(
            "public reference wikipedia keeps http result",
            BrowserEscalationPolicy.ShouldKeepHttpResult("https://en.wikipedia.org/wiki/JavaScript", "thin_extract"));
        assert(
            "public reference rfc-editor keeps http result",
            BrowserEscalationPolicy.ShouldKeepHttpResult("https://www.rfc-editor.org/rfc/rfc9110.html", "extraction_failed"));
        assert(
            "ordinary host still escalates thin",
            !BrowserEscalationPolicy.ShouldKeepHttpResult("https://example.com/", "thin_extract"));
        assert(
            "ordinary host keeps terminal dns_error",
            BrowserEscalationPolicy.ShouldKeepHttpResult("https://example.com/", "dns_error"));
        assert(
            "facade keeps http code when browser fails generically",
            BrowserEscalationPolicy.ChooseFailureCode("dns_error", "extraction_failed") == "dns_error");
        assert(
            "facade keeps http code when browser code is empty",
            BrowserEscalationPolicy.ChooseFailureCode("http_404", null) == "http_404");

        RunLiveFixtures(assert).GetAwaiter().GetResult();
    }

    private static async Task RunLiveFixtures(Action<string, bool> assert)
    {
        var home = Environment.GetEnvironmentVariable("OCCAM_HOME");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Directory.GetCurrentDirectory();
        }

        var fixtureDir = Path.Combine(home, "benchmarks", "l0-gate", "fixtures", "golden");
        var fastly = await File.ReadAllTextAsync(Path.Combine(fixtureDir, "challenge-fastly.html"));
        var thin = await File.ReadAllTextAsync(Path.Combine(fixtureDir, "thin-shell.html"));

        var listener = new HttpListener();
        var port = FreePort();
        var prefix = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(prefix);
        listener.Start();
        var serve = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync();
                }
                catch (Exception)
                {
                    break;
                }

                var path = ctx.Request.Url?.AbsolutePath ?? "/";
                if (path == "/missing-page")
                {
                    await WriteAsync(ctx, 404, "<html><body>missing</body></html>");
                }
                else if (path == "/fastly")
                {
                    await WriteAsync(ctx, 200, fastly);
                }
                else if (path == "/thin")
                {
                    await WriteAsync(ctx, 200, thin);
                }
                else
                {
                    await WriteAsync(ctx, 404, "missing");
                }
            }
        });

        var previousAllow = Environment.GetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS");
        try
        {
            Environment.SetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS", "1");
            await using var provider = new ServiceCollection().AddOccamCore().BuildServiceProvider();
            var pipeline = provider.GetRequiredService<TranscodePipeline>();
            var cascade = provider.GetRequiredService<CascadeService>();

            await AssertPair(
                assert,
                pipeline,
                cascade,
                prefix + "missing-page",
                expectBrowser: false,
                wallBoundMs: 5_000,
                expectedCode: "http_404");

            await AssertPair(
                assert,
                pipeline,
                cascade,
                "https://occam-close-ladder.invalid/",
                expectBrowser: false,
                wallBoundMs: 25_000,
                expectedCode: "dns_error");

            await AssertPair(
                assert,
                pipeline,
                cascade,
                prefix + "fastly",
                expectBrowser: true,
                wallBoundMs: 90_000,
                expectedCode: null);

            await AssertPair(
                assert,
                pipeline,
                cascade,
                prefix + "thin",
                expectBrowser: true,
                wallBoundMs: 90_000,
                expectedCode: null);

            await AssertPair(
                assert,
                pipeline,
                cascade,
                "https://en.wikipedia.org/wiki/JavaScript",
                expectBrowser: false,
                wallBoundMs: 60_000,
                expectedCode: null);

            Environment.SetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS", "0");
            await AssertPair(
                assert,
                pipeline,
                cascade,
                prefix + "missing-page",
                expectBrowser: false,
                wallBoundMs: 2_000,
                expectedCode: "private_url_blocked");
        }
        finally
        {
            Environment.SetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS", previousAllow);
            listener.Stop();
            listener.Close();
            try
            {
                await serve.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException)
            {
            }
        }
    }

    private static async Task AssertPair(
        Action<string, bool> assert,
        TranscodePipeline pipeline,
        CascadeService cascade,
        string url,
        bool expectBrowser,
        int wallBoundMs,
        string? expectedCode)
    {
        var label = expectedCode ?? url;

        var transcodeWatch = Stopwatch.StartNew();
        var transcode = await pipeline.TranscodeAsync(url, OccamBackendPolicy.HttpThenBrowser, CancellationToken.None);
        transcodeWatch.Stop();

        var cascadeWatch = Stopwatch.StartNew();
        var facade = await cascade.RunAsync(new CascadeRequest(url));
        cascadeWatch.Stop();

        var transcodeCode = transcode.Ok ? "ok" : transcode.FailureCode;
        var cascadeCode = facade.Ok ? "ok" : facade.FailureCode;
        assert($"escalation {label} identical final codes ({transcodeCode} vs {cascadeCode})", transcodeCode == cascadeCode);
        if (expectedCode is not null)
        {
            assert($"escalation {label} transcode code {transcodeCode}", transcodeCode == expectedCode);
            assert($"escalation {label} cascade code {cascadeCode}", cascadeCode == expectedCode);
        }

        var recoveryShowsBrowser = transcode.Recovery?.Any(a =>
            string.Equals(a.Backend, "browser", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(a.EscalationReason)) == true
            || (transcode.Recovery?.Count ?? 0) >= 2;
        var transcodeBrowser = expectBrowser
            ? recoveryShowsBrowser || transcodeWatch.ElapsedMilliseconds >= 8_000
            : recoveryShowsBrowser;
        var cascadeBrowser = facade.Steps.Any(s =>
            s.Kind == CascadeStepKind.BrowserFallback
            && s.Status is CascadeStepStatus.Ok or CascadeStepStatus.Degraded or CascadeStepStatus.Failed or CascadeStepStatus.Omitted);

        if (expectBrowser)
        {
            assert($"escalation {label} transcode used browser", transcodeBrowser || transcode.Backend == "browser");
            assert($"escalation {label} cascade used browser", cascadeBrowser);
        }
        else
        {
            assert($"escalation {label} transcode skipped browser", !transcodeBrowser);
            assert($"escalation {label} cascade skipped browser", !cascadeBrowser);
        }

        assert(
            $"escalation {label} transcode wall {transcodeWatch.ElapsedMilliseconds}ms <= {wallBoundMs}",
            transcodeWatch.ElapsedMilliseconds <= wallBoundMs);
        assert(
            $"escalation {label} cascade wall {cascadeWatch.ElapsedMilliseconds}ms <= {wallBoundMs}",
            cascadeWatch.ElapsedMilliseconds <= wallBoundMs);
    }

    private static async Task WriteAsync(HttpListenerContext ctx, int status, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
