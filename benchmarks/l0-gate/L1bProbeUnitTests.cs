using OccamMcp.Core.Access;
using OccamMcp.Core.Abstractions;
using OccamMcp.Core.PostProcessors;
using OccamMcp.Core.Probe;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Semantics;
using OccamMcp.Core.Session;
using OccamMcp.Core.Text;
using OccamMcp.Core.Workers;

namespace OccamMcp.L0Gate;

internal static class L1bProbeUnitTests
{
    // Regex baseline captured 2026-06-15 (Tier-A phase 3 parity lock).
    private const int BaselineDocsVisibleText = 185;
    private const int BaselineSpaVisibleText = 3;
    private const int BaselineOpenAiVisibleText = 858;
    private const int BaselineIgVisibleText = 427;
    private const int BaselineLiVisibleText = 429;

    public static void Run(Action<string, bool> assert)
    {
        RunClassifier(assert);
        RunChallengeDetector(assert);
        RunDomainTier(assert);
        RunLoginWall(assert);
        RunSharedAccessClassifier(assert);
        RunHttpThenBrowserPublicReference(assert);
        RunFastlyChallengeTests(assert);
        RunSocialMeta(assert);
    }

    private static void RunClassifier(Action<string, bool> assert)
    {
        var docsHtml = """
            <!DOCTYPE html><html><head><title>API Guide</title></head>
            <body><main><h1>API Guide</h1><p>Long documentation content about authentication and tokens for developers.</p>
            <p>More paragraphs with enough visible text to avoid SPA shell detection in probe classifier.</p></main></body></html>
            """;
        var fetch = new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://developer.mozilla.org/en-US/docs/Web/JavaScript/Guide",
            FinalUrl = "https://developer.mozilla.org/en-US/docs/Web/JavaScript/Guide",
            HtmlBytes = docsHtml.Length,
            HtmlSample = docsHtml,
        };
        var classification = HtmlProbeClassifier.Classify(fetch);
        assert("l1b classify documentation", classification.PageClass is "documentation" or "static_article");
        assert("l1b classify static docs no js", !classification.Signals.RequiresJavascript);
        assert("l1b visible text docs fixture", HtmlProbeClassifierVisibleText(docsHtml) == BaselineDocsVisibleText);

        var spaHtml = """
            <!DOCTYPE html><html><head><title>SPA</title></head>
            <body><div id="__nuxt__"></div><script>window.__NUXT__={}</script></body></html>
            """;
        var spaFetch = new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://nuxt.com/docs",
            FinalUrl = "https://nuxt.com/docs",
            HtmlBytes = spaHtml.Length,
            HtmlSample = spaHtml,
        };
        var spaClass = HtmlProbeClassifier.Classify(spaFetch);
        assert("l1b classify spa shell", spaClass.Signals.SpaShell);
        assert("l1b classify spa requires js", spaClass.Signals.RequiresJavascript);
        assert("l1b visible text spa fixture", HtmlProbeClassifierVisibleText(spaHtml) == BaselineSpaVisibleText);
    }

    private static void RunChallengeDetector(Action<string, bool> assert)
    {
        var html = "<html><body>Just a moment... Checking your browser before accessing. Ray ID: abc</body></html>";
        var hint = ChallengeKindClassifier.DetectHint(html, 503, "https://example.com");
        assert("l1b challenge js_challenge", hint?.Kind == "js_challenge");
        assert("l1b challenge not heal eligible", hint is { HealEligible: false });
        assert("l1b soft challenge try_browser", hint?.RecommendedAction == "try_browser");

        var genericHtml = "<html><body><h1>Attention Required</h1><p>Verify you are human to continue.</p></body></html>";
        var genericHint = ChallengeKindClassifier.DetectHint(genericHtml, 403, "https://market.example/");
        assert("l1b generic_challenge kind", genericHint?.Kind == "generic_challenge");
        assert("l1b generic_challenge try_browser", genericHint?.RecommendedAction == "try_browser");

        var turnstileHtml = "<html><body>challenges.cloudflare.com/turnstile widget</body></html>";
        var turnstileHint = ChallengeKindClassifier.DetectHint(turnstileHtml, 200, "https://market.example/");
        assert("l1b turnstile hard stop", turnstileHint is { Kind: "turnstile", RecommendedAction: "skip_url" });

        var docsHtml = """
            <!DOCTYPE html><html><head><title>API Guide</title></head>
            <body><main><h1>API Guide</h1><h2>Rate limits</h2>
            <p>Rate limits protect the platform. Each API key has a per-minute request quota and retry guidance.</p>
            <p>More documentation paragraphs with enough visible text to avoid false challenge detection on docs pages.</p>
            </main></body></html>
            """;
        var rateLimitHint = ChallengeKindClassifier.DetectHint(docsHtml, 200, "https://platform.openai.com/docs/concepts/rate-limits", 0.25);
        assert("l1b docs rate limits not challenge", rateLimitHint is null);

        var openAiHtml = """
            <!DOCTYPE html><html><head><title>Key concepts</title></head>
            <body><main><h1>Key concepts</h1><h2>Text generation models</h2>
            <p>Text generation models are a type of large language model that can generate text.</p>
            <h2>Rate limits</h2>
            <p>Rate limits protect the API. Each key has a per-minute quota and retry guidance for rate limit errors.</p>
            <p>Additional documentation paragraphs with enough visible prose to represent a real docs article body on OpenAI platform.</p>
            <p>More content about embeddings, tokens, and tokenization for developers reading the concepts guide page.</p>
            <p>Tokenization splits text into tokens for model input. Embeddings map text to vectors for semantic search and clustering tasks.</p>
            <p>Developers should understand context windows, prompt design, and how rate limits apply per organization and per API key tier.</p>
            <p>Further sections describe fine-tuning, batch APIs, structured outputs, and safety tooling available on the platform documentation site.</p>
            </main></body></html>
            """;
        var openAiHint = ChallengeKindClassifier.DetectHint(
            openAiHtml,
            200,
            "https://developers.openai.com/api/docs/concepts",
            0.04,
            1200);
        assert("l1b openai low ratio high prose not challenge", openAiHint is null);

        var truncatedOpenAi = openAiHtml[..Math.Min(openAiHtml.Length, 256 * 1024)];
        assert("l1b visible text openai truncated", HtmlProbeClassifierVisibleText(truncatedOpenAi) == BaselineOpenAiVisibleText);
        var truncatedHint = ChallengeKindClassifier.DetectHint(
            truncatedOpenAi,
            200,
            "https://developers.openai.com/api/docs/concepts",
            0.04,
            HtmlProbeClassifierVisibleText(truncatedOpenAi));
        assert("l1b openai truncated sample not challenge", truncatedHint is null);

        var truncatedClass = HtmlProbeClassifier.Classify(new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://platform.openai.com/docs/concepts",
            FinalUrl = "https://developers.openai.com/api/docs/concepts",
            HtmlBytes = truncatedOpenAi.Length,
            HtmlSample = truncatedOpenAi,
        });
        assert("l1b openai probe transcode consistent", !truncatedClass.Signals.LikelyChallenge);
        assert("l1b openai probe not challenge class", truncatedClass.PageClass != "challenge");

        // 1. FP: content-rich SSR listing (visibleText >= 1000, visibleRatio ~0.023 via markup)
        //    with reCAPTCHA sitekey inside inline <script> config must NOT be classified as challenge.
        var listingText = string.Concat(Enumerable.Repeat("RTX 3060 12GB GDDR6 graphics card Minsk listing card item. ", 20));
        var markupPadding = string.Concat(Enumerable.Repeat("<div class=\"card-grid-slot-wrapper-shell\" data-slot=\"item\"></div>", 720));
        var scriptConfigListingHtml =
            "<!DOCTYPE html><html><head><title>Listings</title>" +
            "<script>window.__ENV__={\"recaptchaData\":{\"recaptchaKey\":\"6Le3U7sUAAAAAC_VZhuDx36gELY8WqZ4wnqyI\"}};</script>" +
            "</head><body><main><h1>Graphics cards</h1><p>" + listingText + "</p>" + markupPadding + "</main></body></html>";
        var scriptConfigVis = HtmlProbeClassifierVisibleText(scriptConfigListingHtml);
        var scriptConfigRatio = (double)scriptConfigVis / scriptConfigListingHtml.Length;
        assert("l1b captcha-in-script fixture shape", scriptConfigVis >= 1000 && scriptConfigRatio < 0.03);
        var scriptConfigClass = HtmlProbeClassifier.Classify(new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://classifieds.example/l/videokarty?query=rtx",
            FinalUrl = "https://classifieds.example/l/videokarty?query=rtx",
            HtmlBytes = scriptConfigListingHtml.Length,
            HtmlSample = scriptConfigListingHtml,
        });
        assert("l1b captcha-in-script not challenge class", scriptConfigClass.PageClass != "challenge");
        assert("l1b captcha-in-script likelyChallenge false", !scriptConfigClass.Signals.LikelyChallenge);
        assert("l1b captcha-in-script challenge null", scriptConfigClass.Challenge is null);
        assert("l1b captcha-in-script no low_visible_text", !scriptConfigClass.RiskFlags.Contains("low_visible_text"));

        // 2. Visible soft wall: HTTP 200 with ~800 chars visible text incl. "Please complete the captcha to continue"
        //    must STILL trigger generic_challenge (location-based, NOT length-based).
        var visibleWallFooter = string.Concat(Enumerable.Repeat("Terms of service privacy policy help center support contact footer links. ", 11));
        var visibleSoftWallHtml =
            "<!DOCTYPE html><html><head><title>Security Check</title><script>window.__cfg={};</script></head>" +
            "<body><main><p>Please complete the captcha to continue browsing this site.</p><p>" + visibleWallFooter + "</p></main></body></html>";
        var visibleWallChars = HtmlProbeClassifierVisibleText(visibleSoftWallHtml);
        assert("l1b visible soft wall >= 700 chars", visibleWallChars >= 700);
        var visibleWallClass = HtmlProbeClassifier.Classify(new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://market.example/protected",
            FinalUrl = "https://market.example/protected",
            HtmlBytes = visibleSoftWallHtml.Length,
            HtmlSample = visibleSoftWallHtml,
        });
        assert("l1b visible soft wall still generic_challenge", visibleWallClass.Challenge?.Kind == "generic_challenge");
        assert("l1b visible soft wall still challenge class", visibleWallClass.PageClass == "challenge" && visibleWallClass.Signals.LikelyChallenge);

        // 3. Script-only shell: visible text < 200 + recaptcha script must STILL be challenge.
        var scriptOnlyShellHtml =
            "<!DOCTYPE html><html><head><title>Loading</title>" +
            "<script>window.__ENV__={\"recaptchaData\":{\"recaptchaKey\":\"6Le3U7sU\"}};</script></head>" +
            "<body><div id=\"__next\">Loading...</div></body></html>";
        assert("l1b script-only shell visible < 200", HtmlProbeClassifierVisibleText(scriptOnlyShellHtml) < 200);
        var scriptOnlyShellClass = HtmlProbeClassifier.Classify(new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://market.example/shell",
            FinalUrl = "https://market.example/shell",
            HtmlBytes = scriptOnlyShellHtml.Length,
            HtmlSample = scriptOnlyShellHtml,
        });
        assert("l1b script-only shell still challenge", scriptOnlyShellClass.PageClass == "challenge" && scriptOnlyShellClass.Signals.LikelyChallenge);
        assert("l1b script-only shell generic_challenge kind", scriptOnlyShellClass.Challenge?.Kind == "generic_challenge");

        // 4. Transcode markdown path unchanged: positive captcha wall + unclosed `<script` in markdown + golden-antibot-article negative.
        assert("l1b transcode markdown captcha positive",
            ChallengePageDetector.LooksLikeChallengePage("Access blocked. Please solve the captcha to continue."));
        var unclosedScriptMarkdown =
            "Inline snippet `<script src=\"app.js\"` mentioned before wall. " +
            string.Concat(Enumerable.Repeat("Additional filler text explaining temporary verification step. ", 10)) +
            "Please complete the captcha to continue.";
        assert("l1b transcode markdown unclosed script > 500 chars", unclosedScriptMarkdown.Length > 500);
        assert("l1b transcode markdown unclosed script still detects captcha",
            ChallengePageDetector.LooksLikeChallengePage(unclosedScriptMarkdown));
        var antibotArticleMd = "# How anti-bot challenge pages work\n\n" +
            string.Concat(Enumerable.Repeat("Content length is the tell when distinguishing a real article about captcha, Cloudflare, and 429 Too Many Requests from a thin interstitial wall. ", 20));
        assert("l1b antibot article > 2000 chars", antibotArticleMd.Length > 2000);
        var postProc = new ChallengePagePostProcessor();
        var antibotOutcome = postProc.Process(
            new TranscodeOutcome(true, antibotArticleMd, "https://docs.example/antibot", "http", null, null, 10),
            new TranscodeContext("https://docs.example/antibot", OccamBackendPolicy.Http, new OccamTranscodeOptions()));
        assert("l1b transcode antibot article negative passes", antibotOutcome.Ok && antibotOutcome.FailureCode is null);

        var igHtml = """
            <!DOCTYPE html><html><head><title>Nat Geo (@natgeo) • Instagram</title>
            <meta property="og:description" content="Step into wonder with National Geographic." /></head>
            <body><main><h1>natgeo</h1>
            <p>269M followers · Step into wonder with National Geographic photography and exploration stories from every corner of the planet.</p>
            <p>Watch a mole-rat farmer tend underground crops in one of our latest reels from the field assignment team.</p>
            <p>Explore climate, wildlife, and human stories through field reporting, maps, and long-form features curated for curious readers worldwide.</p>
            <script src="https://newassets.hcaptcha.com/captcha/v1/api.js"></script>
            <div class="login">Log in to see more</div></main></body></html>
            """;
        var igProse = HtmlProbeClassifierVisibleText(igHtml);
        assert("l1b visible text instagram fixture", igProse == BaselineIgVisibleText);
        var igHint = ChallengeKindClassifier.DetectHint(
            igHtml,
            200,
            "https://www.instagram.com/natgeo/",
            0.03,
            igProse);
        assert("l1b instagram hcaptcha widget not hard stop", igHint is null);

        var igClass = HtmlProbeClassifier.Classify(new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://www.instagram.com/natgeo/",
            FinalUrl = "https://www.instagram.com/natgeo/",
            HtmlBytes = igHtml.Length,
            HtmlSample = igHtml,
        });
        assert("l1b instagram public profile not challenge class", igClass.PageClass != "challenge");
        assert("l1b instagram public profile no likely challenge", !igClass.Signals.LikelyChallenge);

        var liHtml = """
            <!DOCTYPE html><html><head><title>Microsoft | LinkedIn</title></head>
            <body><main><h1>Microsoft</h1>
            <p>Our mission is to empower every person and every organization on the planet to achieve more.</p>
            <p>Updates about Project Ex Vivo, AI Diffusion Report, and company news for partners and customers worldwide.</p>
            <p>Join our community of professionals exploring cloud, productivity, and AI innovation across industries.</p>
            <div>captcha verify you are human widget embedded in footer scripts for bot detection on some pages</div>
            </main></body></html>
            """;
        var liProse = HtmlProbeClassifierVisibleText(liHtml);
        assert("l1b visible text linkedin fixture", liProse == BaselineLiVisibleText);
        var liHint = ChallengeKindClassifier.DetectHint(
            liHtml,
            200,
            "https://www.linkedin.com/company/microsoft/",
            0.04,
            liProse);
        assert("l1b linkedin generic captcha noise suppressed", liHint is null);
    }

    private static int HtmlProbeClassifierVisibleText(string html) =>
        HtmlVisibleTextScanner.CountVisibleText(html);

    private static void RunLoginWall(Action<string, bool> assert)
    {
        // WebFetch baseline: ngx_http_core_module — auth_delay mentions "password"; proxy_pass uses login.example.com
        const string nginxCoreUrl = "https://nginx.org/en/docs/http/ngx_http_core_module.html";
        var nginxModuleMd = """
            # Module ngx_http_core_module

            ## auth_delay

            Delays processing of unauthorized requests with 401 response code to prevent timing attacks when access is limited by password, by the result of subrequest, or by JWT.

            ## listen

            Sets the addresses and port for the accepted connections. Syntax: `listen` address[:port] ...

            ## server_name

            Sets names of a virtual server, for example:

            ```
            location = /user {
                proxy_pass http://login.example.com;
            }
            ```
            """;

        assert("l1b login wall nginx core module not wall", !LoginWallDetector.LooksLikeLoginWall(nginxModuleMd, nginxCoreUrl));
        assert("l1b login wall tier_a_docs reference", DomainTierRegistry.IsTierADocsReferencePage(nginxCoreUrl));
        assert("l1b public reference rfc-editor", DomainTierRegistry.IsPublicReferencePage("https://www.rfc-editor.org/rfc/rfc9110.html"));
        assert("l1b public reference wikipedia", DomainTierRegistry.IsPublicReferencePage("https://en.wikipedia.org/wiki/JavaScript"));

        var rfcLoginMd = """
            # RFC 9110

            The user authentication scheme is based on a username and password.
            Clients MUST NOT send passwords in clear text.
            Authentication required for some origins is described in Section 11.
            """;
        assert("l1b login wall rfc spec not wall", !LoginWallDetector.LooksLikeLoginWall(rfcLoginMd, "https://www.rfc-editor.org/rfc/rfc9110.html"));

        var realWallMd = "# Sign in\n\nPlease log in to continue.\n\nPassword: ______";
        assert("l1b login wall explicit phrase still stops", LoginWallDetector.LooksLikeLoginWall(realWallMd, "https://app.example.com/dashboard"));

        var loginPathUrl = "https://nginx.org/en/login";
        assert("l1b login wall login path still stops", LoginWallDetector.LooksLikeLoginWall("public docs", loginPathUrl));

        assert("l1b login wall ssl_password_file not password word", !TextNeedle.ContainsWord("ssl_password_file directive", "password"));
        assert("l1b login wall hostname login not phrase", !TextNeedle.ContainsAnyPhrase("proxy_pass http://login.example.com;", "sign in", "log in", "log in to", "sign in to"));
    }

    private static void RunSharedAccessClassifier(Action<string, bool> assert)
    {
        const string publicUrl = "https://example.com/docs/authentication";
        var terminology = AccessClassifier.Classify(AccessEvidenceAdapters.FromMarkdown(
            "# Authentication\n\nThis guide explains identity, passwords, and how to sign in to the API.",
            publicUrl,
            publicUrl,
            200));
        assert("l1b access terminology alone unknown", terminology.Disposition == AccessDisposition.Unknown);
        assert("l1b access terminology alone no login", !terminology.RequiresLogin);

        var pathOnly = AccessClassifier.Classify(AccessEvidenceAdapters.FromMarkdown(
            "# Public documentation\n\nThis page contains enough public guidance to remain usable without an account.",
            "https://example.com/login",
            "https://example.com/login",
            200));
        assert("l1b access login path alone unknown", pathOnly.Disposition == AccessDisposition.Unknown);
        assert("l1b access login path alone no hard stop", !pathOnly.RequiresLogin);

        const string realWall = "# Sign in\n\nEmail address\n\nPassword\n\nSign in";
        var restricted = AccessClassifier.Classify(AccessEvidenceAdapters.FromMarkdown(
            realWall,
            "https://app.example.com/dashboard",
            "https://app.example.com/dashboard",
            200));
        assert("l1b access blocking identity ui restricted", restricted.Disposition == AccessDisposition.Restricted);
        assert("l1b access restricted has stable code", restricted.EvidenceCodes.Contains("blocking_identity_ui", StringComparer.Ordinal));

        var errorShell = AccessClassifier.Classify(AccessEvidenceAdapters.FromTranscode(
            new OccamMcp.Core.Workers.WorkerAccessEvidenceInfo { HasUsableContent = true },
            "## This page couldn’t load\n\nReload to try again, or go back.",
            "https://example.test/app",
            "https://example.test/app",
            200));
        assert("l1b error shell is unknown not restricted", errorShell.Disposition == AccessDisposition.Unknown);
        assert("l1b error shell evidence code", errorShell.EvidenceCodes.Contains("error_shell", StringComparer.Ordinal));
        assert("l1b error shell confidence 0", errorShell.Confidence == 0);

        var gatedArticle = AccessClassifier.Classify(AccessEvidenceAdapters.FromMarkdown(
            "# How closures capture variables\n\n" +
            "A closure is a function plus the lexical environment recorded when that function was created. " +
            "The inner function can still read outer bindings after the outer function has returned. " +
            "Declare the outer function and its locals, return an inner function that reads those locals, " +
            "then call the inner function later and observe the captured values. This paragraph exists so " +
            "the fixture stays above the usable-content floor while remaining a documentation article. " +
            "The HTTP status may be 403 while the extracted article is still a real document with steps and a code sample.\n",
            "https://example.test/q/1",
            "https://example.test/q/1",
            403));
        assert("l1b 403 usable article is blocked-but-content", gatedArticle.Disposition == AccessDisposition.BlockedButContentAvailable);
        assert("l1b 403 usable article is not login-required", !gatedArticle.RequiresLogin);
        assert("l1b 403 usable article keeps http_403 evidence", gatedArticle.EvidenceCodes.Contains("http_403", StringComparer.Ordinal));
        assert("l1b 403 usable article public status", SemanticOutcomeMapper.ToPublicAccessStatus(gatedArticle.Disposition) == "blocked-but-content-available");

        var gatedShell = AccessClassifier.Classify(AccessEvidenceAdapters.FromMarkdown(
            "Just a moment...\n\nChecking your browser.",
            "https://example.test/q/1",
            "https://example.test/q/1",
            403));
        assert("l1b 403 thin shell is not content-available", gatedShell.Disposition != AccessDisposition.BlockedButContentAvailable);
        assert("l1b 403 thin shell is not restricted-from-status-alone", gatedShell.Disposition != AccessDisposition.Restricted);

        var processor = new RequiresLoginPostProcessor();
        var gatedUrl = "https://example.test/q/1";
        var gatedKeep = processor.Process(
            new TranscodeOutcome(
                true,
                "# How closures capture variables\n\n" +
                "A closure is a function plus the lexical environment recorded when that function was created. " +
                "The inner function can still read outer bindings after the outer function has returned. " +
                "Declare the outer function and its locals, return an inner function that reads those locals, " +
                "then call the inner function later and observe the captured values. This paragraph exists so " +
                "the fixture stays above the usable-content floor while remaining a documentation article. " +
                "The HTTP status may be 403 while the extracted article is still a real document with steps and a code sample.\n",
                gatedUrl,
                "browser",
                null,
                null,
                StatusCode: 403),
            new TranscodeContext(gatedUrl, OccamBackendPolicy.HttpThenBrowser, new OccamTranscodeOptions()));
        assert("l1b 403 usable article stays ok", gatedKeep.Ok);
        assert("l1b 403 usable article keeps status", gatedKeep.StatusCode == 403);
        assert("l1b 403 usable article access stays content-available",
            gatedKeep.AccessAssessment?.Disposition == AccessDisposition.BlockedButContentAvailable);

        var context = new TranscodeContext(
            publicUrl,
            OccamBackendPolicy.HttpThenBrowser,
            new OccamTranscodeOptions());
        var proseOutcome = new TranscodeOutcome(
            true,
            "# Authentication\n\nAuthentication required is an HTTP concept described by this public guide.",
            publicUrl,
            "http",
            null,
            null,
            StatusCode: 200);
        var proseProcessed = processor.Process(proseOutcome, context);
        assert("l1b access postprocessor keeps public prose", proseProcessed.Ok);
        assert("l1b access postprocessor records unknown", proseProcessed.AccessAssessment?.Disposition == AccessDisposition.Unknown);

        var wallOutcome = new TranscodeOutcome(
            true,
            realWall,
            "https://app.example.com/dashboard",
            "browser",
            null,
            null,
            StatusCode: 200);
        var wallProcessed = processor.Process(
            wallOutcome,
            new TranscodeContext(
                "https://app.example.com/dashboard",
                OccamBackendPolicy.Browser,
                new OccamTranscodeOptions()));
        assert("l1b access postprocessor stops blocking ui", !wallProcessed.Ok && wallProcessed.FailureCode == "requires_login");
        assert("l1b access postprocessor preserves assessment", wallProcessed.AccessAssessment?.Disposition == AccessDisposition.Restricted);
    }

    private static void RunHttpThenBrowserPublicReference(Action<string, bool> assert)
    {
        const string rfcUrl = "https://www.rfc-editor.org/rfc/rfc9110.html";
        const string rfcMd = "# RFC 9110: HTTP Semantics\n\n## 1. Introduction\n\nThe Hypertext Transfer Protocol (HTTP) is a family of stateless, application-level, request/response protocols.";
        var httpBackend = new CountingStubBackend(
            "http",
            _ => new ExtractRunResult(true, rfcMd, "local_http", null, 120, rfcUrl, false));
        var browserBackend = new CountingStubBackend(
            "browser",
            _ => new ExtractRunResult(false, null, "browser_playwright", "extraction_failed", 500, rfcUrl, false));

        var router = new OccamRouter([httpBackend, browserBackend]);
        var outcome = router.Transcode(rfcUrl, OccamBackendPolicy.HttpThenBrowser, CancellationToken.None);

        assert("l1b http_then_browser rfc ok", outcome.Ok);
        assert("l1b http_then_browser rfc markdown", outcome.Markdown?.Contains("RFC 9110", StringComparison.Ordinal) == true);
        assert("l1b http_then_browser rfc skips browser", httpBackend.CallCount == 1 && browserBackend.CallCount == 0);

        var spaHttp = new CountingStubBackend(
            "http",
            _ => new ExtractRunResult(false, null, "local_http", "extraction_failed", 80, "https://dev.to/x", false));
        var spaBrowser = new CountingStubBackend(
            "browser",
            _ => new ExtractRunResult(true, "# Article\n\nBody text.", "browser_playwright", null, 200, "https://dev.to/x", false));
        var spaRouter = new OccamRouter([spaHttp, spaBrowser]);
        var spaOutcome = spaRouter.Transcode("https://dev.to/sylwia-lask/article", OccamBackendPolicy.HttpThenBrowser, CancellationToken.None);

        assert("l1b http_then_browser spa escalates browser", spaHttp.CallCount == 1 && spaBrowser.CallCount == 1);
        assert("l1b http_then_browser spa ok", spaOutcome.Ok);

        const string soUrl = "https://stackoverflow.com/questions/1";
        const string soBrowserMd = "# How closures capture variables\n\n" +
            "A closure is a function plus the lexical environment recorded when that function was created. " +
            "The inner function can still read outer bindings after the outer function has returned. " +
            "Declare the outer function and its locals, return an inner function that reads those locals, " +
            "then call the inner function later and observe the captured values. This paragraph exists so " +
            "the fixture stays above the usable-content floor while remaining a documentation article. " +
            "The HTTP status may be 403 while the extracted article is still a real document with steps and a code sample.\n";
        const string soHttpMd = soBrowserMd + "\nAccepted answer with additional explanation and a second code sample.\n";
        var cookieHttp = new CountingStubBackend(
            "http",
            (_, n) => n == 1
                ? new ExtractRunResult(false, null, "local_http", "http_403", 80, soUrl, false, StatusCode: 403)
                : new ExtractRunResult(true, soHttpMd, "local_http", null, 90, soUrl, false, StatusCode: 200));
        var cookieBrowser = new CountingStubBackend(
            "browser",
            _ => new ExtractRunResult(
                true, soBrowserMd, "browser_playwright", null, 200, soUrl, false,
                StatusCode: 403, HarvestedCookieHeader: "prov=abc"));
        var cookieRouter = new OccamRouter([cookieHttp, cookieBrowser]);
        var cookieOutcome = cookieRouter.Transcode(soUrl, OccamBackendPolicy.HttpThenBrowser, CancellationToken.None);
        assert("l1b cookie retry calls http twice", cookieHttp.CallCount == 2 && cookieBrowser.CallCount == 1);
        assert("l1b cookie retry prefers 200 http", cookieOutcome.Ok && cookieOutcome.StatusCode == 200);
        assert("l1b cookie retry backend is http", cookieOutcome.Backend == "local_http");
        assert("l1b cookie retry recovery reason",
            cookieOutcome.Recovery?.Any(a => a.EscalationReason == "browser_cookie_retry") == true);

        var noCookieHttp = new CountingStubBackend(
            "http",
            _ => new ExtractRunResult(false, null, "local_http", "http_403", 80, soUrl, false, StatusCode: 403));
        var noCookieBrowser = new CountingStubBackend(
            "browser",
            _ => new ExtractRunResult(true, soBrowserMd, "browser_playwright", null, 200, soUrl, false, StatusCode: 403));
        var noCookieRouter = new OccamRouter([noCookieHttp, noCookieBrowser]);
        var noCookieOutcome = noCookieRouter.Transcode(soUrl, OccamBackendPolicy.HttpThenBrowser, CancellationToken.None);
        assert("l1b no harvest skips http retry", noCookieHttp.CallCount == 1 && noCookieBrowser.CallCount == 1);
        assert("l1b no harvest keeps browser", noCookieOutcome.Ok && noCookieOutcome.StatusCode == 403);
        var mergedCookies = FetchHeadersScope.MergeCookieHeader("sid=old; theme=dark", "sid=new");
        assert("l1b cookie merge harvested wins",
            mergedCookies.Contains("sid=new", StringComparison.Ordinal)
            && mergedCookies.Contains("theme=dark", StringComparison.Ordinal)
            && !mergedCookies.Contains("sid=old", StringComparison.Ordinal));
    }

    private static void RunFastlyChallengeTests(Action<string, bool> assert)
    {
        var occamHome = WorkerPaths.ResolveOccamHome() ?? Directory.GetCurrentDirectory();
        var fixturePath = Path.Combine(occamHome, "benchmarks", "l0-gate", "fixtures", "golden", "challenge-fastly.html");
        assert("l1b fastly fixture exists", File.Exists(fixturePath));
        if (!File.Exists(fixturePath))
        {
            return;
        }

        var html = File.ReadAllText(fixturePath);

        // 1. HtmlProbeClassifier against the shared committed fixture.
        var probeClass = HtmlProbeClassifier.Classify(new ProbeFetchResult
        {
            Ok = true,
            StatusCode = 200,
            RequestedUrl = "https://pypi.org/project/django/",
            FinalUrl = "https://pypi.org/project/django/",
            HtmlBytes = html.Length,
            HtmlSample = html,
        });
        assert("l1b fastly probe pageClass is challenge", probeClass.PageClass == "challenge");
        assert("l1b fastly probe challengeKind is js_challenge", probeClass.Challenge?.Kind == "js_challenge");
        assert("l1b fastly probe recommendedAction is try_browser", probeClass.Challenge?.RecommendedAction == "try_browser");
        assert("l1b fastly probe likelyChallenge signal", probeClass.Signals.LikelyChallenge);

        // 2. Vendor-marker strictness: raw HTML only, both markers required, no markdown copy heuristics.
        assert("l1b fastly title alone not challenge",
            ChallengeKindClassifier.DetectHint("<html><head><title>Client Challenge</title></head><body><p>Normal</p></body></html>", 200, contentIsHtml: true) is null);
        assert("l1b fastly path alone not challenge",
            ChallengeKindClassifier.DetectHint("<html><head><title>Docs</title></head><body><p>/_fs-ch- path</p></body></html>", 200, contentIsHtml: true) is null);
        assert("l1b fastly markdown copy not challenge",
            ChallengeKindClassifier.DetectHint(
                "# Client Challenge\n\nA required part of this site couldn’t load. This may be due to a browser extension, network issues, or browser settings.",
                200,
                contentIsHtml: false) is null);

        // 3. Real http-extract worker served the shared fixture over local loopback + OccamRouter:
        //    - backend_policy=http stays typed captcha_or_challenge
        //    - backend_policy=http_then_browser escalates to browser
        var savedPrivate = Environment.GetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS");
        var savedHttpDaemon = Environment.GetEnvironmentVariable("OCCAM_HTTP_DAEMON");
        var fixtureBytes = System.Text.Encoding.UTF8.GetBytes(html);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var fixtureUrl = $"http://127.0.0.1:{port}/project/django/";
        var serverTask = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                System.Net.Sockets.TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var stream = client.GetStream();
                            var buf = new byte[2048];
                            _ = await stream.ReadAsync(buf, cts.Token).ConfigureAwait(false);
                            var header = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: private, no-store\r\nContent-Length: {fixtureBytes.Length}\r\nConnection: close\r\n\r\n";
                            var headerBytes = System.Text.Encoding.ASCII.GetBytes(header);
                            await stream.WriteAsync(headerBytes, cts.Token).ConfigureAwait(false);
                            await stream.WriteAsync(fixtureBytes, cts.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            // ignore disconnect
                        }
                    }
                });
            }
        });

        try
        {
            Environment.SetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS", "1");
            Environment.SetEnvironmentVariable("OCCAM_HTTP_DAEMON", "0");
            HttpDaemonHost.Stop();
            var workerPaths = WorkerPaths.Resolve();
            var httpBackend = new OccamMcp.Core.Backends.HttpExtractBackend(
                new HttpExtractRunner(workerPaths, new OccamMcp.Core.Services.RoundRobinProxyRotationService()),
                workerPaths);
            const string resolvedMd = "# Django\n\nDjango is a high-level Python web framework that encourages rapid development and clean, pragmatic design with batteries included and full documentation.";
            var browserBackend = new CountingStubBackend(
                "browser",
                _ => new ExtractRunResult(true, resolvedMd, "browser_playwright", null, 150, fixtureUrl, false, StatusCode: 200));
            var router = new OccamRouter([httpBackend, browserBackend]);

            var httpOnly = router.Transcode(fixtureUrl, OccamBackendPolicy.Http, CancellationToken.None);
            assert("l1b fastly http policy fails typed", !httpOnly.Ok && httpOnly.FailureCode == "captcha_or_challenge");
            assert("l1b fastly http policy does not call browser", browserBackend.CallCount == 0);

            var escalated = router.Transcode(fixtureUrl, OccamBackendPolicy.HttpThenBrowser, CancellationToken.None);
            assert("l1b fastly http_then_browser escalates to browser", browserBackend.CallCount == 1);
            assert("l1b fastly http_then_browser succeeds via browser", escalated.Ok && escalated.Backend == "browser_playwright");
            assert("l1b fastly http_then_browser records http captcha_or_challenge",
                escalated.Recovery is { Count: 2 }
                && escalated.Recovery[0].FailureCode == "captcha_or_challenge"
                && escalated.Recovery[1].EscalationReason == "captcha_or_challenge");
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
            try { serverTask.Wait(TimeSpan.FromSeconds(2)); } catch { }
            Environment.SetEnvironmentVariable("OCCAM_ALLOW_PRIVATE_URLS", savedPrivate);
            Environment.SetEnvironmentVariable("OCCAM_HTTP_DAEMON", savedHttpDaemon);
        }
    }

    private sealed class CountingStubBackend : IExtractBackend
    {
        private readonly Func<string, int, ExtractRunResult> _extract;

        public CountingStubBackend(string name, Func<string, ExtractRunResult> extract)
            : this(name, (url, _) => extract(url))
        {
        }

        public CountingStubBackend(string name, Func<string, int, ExtractRunResult> extract)
        {
            Name = name;
            _extract = extract;
        }

        public string Name { get; }
        public bool IsReady => true;
        public int CallCount { get; private set; }

        public ValueTask<ExtractRunResult> ExtractAsync(string url, CancellationToken cancellationToken)
        {
            CallCount++;
            return ValueTask.FromResult(_extract(url, CallCount));
        }
    }

    private static void RunSocialMeta(Action<string, bool> assert)
    {
        var forward = """
            <!DOCTYPE html><html lang="en-US"><head>
            <meta property="og:title" content="Forward OG Title" />
            <meta property="og:description" content="Forward OG Desc" />
            <meta property="og:image" content="/assets/hero.png" />
            <meta property="og:site_name" content="Example Docs" />
            <meta property="twitter:card" content="summary" />
            <meta name="title" content="Name Title Fallback" />
            </head><body></body></html>
            """;
        var forwardMeta = HtmlSocialMetaExtractor.Extract(forward, "https://example.com/docs/page");
        assert("l1b social forward og:title", forwardMeta.Title == "Forward OG Title");
        assert("l1b social forward og:description", forwardMeta.Description == "Forward OG Desc");
        assert("l1b social forward og:image abs", forwardMeta.Image == "https://example.com/assets/hero.png");
        assert("l1b social forward site_name", forwardMeta.SiteName == "Example Docs");
        assert("l1b social forward twitter:card", forwardMeta.TwitterCard == "summary");
        assert("l1b social forward html lang", forwardMeta.Lang == "en-US");

        var reverse = """
            <html lang='ru'><head>
            <meta content="Reverse Title" property="og:title" />
            <meta content="Reverse Desc" name="description" />
            <meta content='/img/cover.jpg' property='og:image' />
            <meta content="summary_large_image" name="twitter:card" />
            </head></html>
            """;
        var reverseMeta = HtmlSocialMetaExtractor.Extract(reverse, "https://cdn.example.com/blog/post");
        assert("l1b social reverse og:title", reverseMeta.Title == "Reverse Title");
        assert("l1b social reverse name description", reverseMeta.Description == "Reverse Desc");
        assert("l1b social reverse og:image abs", reverseMeta.Image == "https://cdn.example.com/img/cover.jpg");
        assert("l1b social reverse twitter name", reverseMeta.TwitterCard == "summary_large_image");
        assert("l1b social reverse html lang", reverseMeta.Lang == "ru");

        var uppercase = """
            <HTML LANG="de"><HEAD>
            <META PROPERTY="OG:TITLE" CONTENT="Upper Title" />
            <META NAME="DESCRIPTION" CONTENT="Upper Desc" />
            </HEAD><BODY></BODY></HTML>
            """;
        var upperMeta = HtmlSocialMetaExtractor.Extract(uppercase);
        assert("l1b social uppercase og:title", upperMeta.Title == "Upper Title");
        assert("l1b social uppercase name description", upperMeta.Description == "Upper Desc");
        assert("l1b social uppercase lang", upperMeta.Lang == "de");

        var titleFallback = """
            <head>
            <meta name="title" content="Only Name Title" />
            <meta name="description" content="Only Name Desc" />
            </head>
            """;
        var fallbackMeta = HtmlSocialMetaExtractor.Extract(titleFallback);
        assert("l1b social name title fallback", fallbackMeta.Title == "Only Name Title");
        assert("l1b social name description fallback", fallbackMeta.Description == "Only Name Desc");

        var htmlEntities = """
            <head><meta property="og:title" content="Fish &amp; Chips" /></head>
            """;
        var entityMeta = HtmlSocialMetaExtractor.Extract(htmlEntities);
        assert("l1b social html decode", entityMeta.Title == "Fish & Chips");

        var empty = HtmlSocialMetaExtractor.Extract("   ");
        assert("l1b social empty html", empty.Title is null && empty.Lang is null);

        var bodyIgnored = """
            <head><meta property="og:title" content="Head Title" /></head>
            <body><meta property="og:title" content="Body Title" /></body>
            """;
        var headOnly = HtmlSocialMetaExtractor.Extract(bodyIgnored);
        assert("l1b social head only not body", headOnly.Title == "Head Title");
    }

    private static void RunDomainTier(Action<string, bool> assert)
    {
        var tier = DomainTierRegistry.TryResolve("https://nginx.org/en/docs/");
        assert("l1b tier nginx docs", tier?.TierId == "tier_a_docs");
        assert("l1b tier nginx http only", tier?.HttpOnly == true);

        var spaTier = DomainTierRegistry.TryResolve("https://nuxt.com/docs/getting-started/introduction");
        assert("l1b tier nuxt spa_docs", spaTier?.TierId == "spa_docs");
    }
}
