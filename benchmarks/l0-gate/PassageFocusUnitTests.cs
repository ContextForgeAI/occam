using OccamMcp.Core.Compile;
using OccamMcp.Core.Routing;

namespace OccamMcp.L0Gate;

internal static class PassageFocusUnitTests
{
    private static readonly string Filler = string.Join("\n\n", Enumerable.Range(1, 30).Select(i =>
        $"Gardeners in district {i} water the roses every morning and prune the hedges before noon."));

    public static void Run(Action<string, bool> assert)
    {
        var rows = string.Concat(Enumerable.Range(1, 80).Select(i =>
            i == 50 ? "| limits.idleTimeout | How long an idle connection stays open. | 90s |\n"
                : $"| limits.knob{i} | Controls an unrelated aspect of the scheduler number {i}. | {i} |\n"));
        var table = $"# Reference\n\n{Filler}\n\n## Limits\n\n| Field | Description | Default |\n| --- | --- | --- |\n{rows}";
        var row = Compile(table, "What is the default idleTimeout", 128);
        assert("passage focus keeps the matching row of a large table", row.Markdown.Contains("90s"));
        assert("passage focus keeps the table header", row.Markdown.Contains("| Field | Description | Default |"));
        assert("passage focus reports focus_window", row is { Truncated: true, TruncationStrategy: "focus_window", TokensEstimated: <= 128 });

        var code = string.Join("\n\n", Enumerable.Range(1, 60).Select(i =>
            i == 40 ? "# Retry budget.\n[ retry_budget: <int> | default = 7 ]" : $"# Setting {i}.\n[ knob_{i}: <int> | default = {i} ]"));
        var fenced = Compile($"# Config\n\n## Global\n\n```yaml\n{code}\n```\n\n{Filler}", "retry_budget default", 128);
        assert("passage focus keeps the matching part of long code", fenced.Markdown.Contains("default = 7"));
        assert("passage focus keeps fences balanced", fenced.Markdown.Split("```").Length % 2 == 1);

        var manual = $"# Manual\n\n{Filler}\n\n[`KeepAlive`](#KeepAlive)\n\nSends a probe after a quiet period.\n\n[`Banner`](#Banner)\n\nPrints a greeting.\n\n{Filler}";
        var entry = Compile(manual, "What does KeepAlive do", 128);
        assert("passage focus joins a term with its description", entry.Markdown.Contains("KeepAlive") && entry.Markdown.Contains("Sends a probe"));

        var options = $"# Server\n\n{Filler}\n\n## server.listenPort\n\n*   **Type:** `number`\n*   **Default:** `5173`\n\n## server.host\n\n*   **Default:** `localhost`\n\n{Filler}";
        assert("passage focus uses the heading as context", Compile(options, "Which port is used by default", 128).Markdown.Contains("5173"));

        var howto = $"# Build\n\n{Filler}\n\n## Sourcemap\n\nEnable it with `--sourcemap` to map output back to the input.\n\n{Filler}";
        assert("passage focus matches joined compounds", Compile(howto, "source maps", 128).Markdown.Contains("--sourcemap"));

        var russian = $"# Справка\n\n{Filler}\n\n## Сеть\n\nСоединения закрываются сервером после пяти минут простоя.\n\n{Filler}";
        assert("passage focus matches inflected Russian", Compile(russian, "Когда закрывается соединение", 128).Markdown.Contains("пяти минут"));

        var longCell = "| limits.idleTimeout | " + string.Concat(Enumerable.Repeat("This sentence explains the option at length. ", 30)) + "| 90s |";
        var wide = Compile(table.Replace("| limits.idleTimeout | How long an idle connection stays open. | 90s |", longCell), "idleTimeout", 128);
        assert("passage focus shortens a wide row and keeps its value", wide.Markdown.Contains("90s") && wide.TokensEstimated <= 128);

        foreach (var prefix in new[] { "Array.", string.Empty })
        {
            const string tail = " This holds for every ordinary object upon which the method was called in strict mode.";
            var reference = "# Array methods\n\n"
                + $"## `{prefix}pop()`\n\nRemoves the last element from an array.\n\n### Return value\n\nThe removed element from the array.{tail}\n\n### Description\n\n{Filler}\n\n"
                + $"## `{prefix}push()`\n\nAdds the specified elements to the end of an array.\n\n### Return value\n\nThe new length property of the object.{tail}\n\n### Description\n\n{Filler}";
            foreach (var query in new[] { "What does Array.push() return", "What does Array push return", "What does push() return" })
            {
                foreach (var budget in new[] { 128, 300 })
                {
                    var scoped = Compile(reference, query, budget).Markdown;
                    assert($"passage focus binds return value to its method ({prefix}push, {query}, {budget})",
                        scoped.Contains("new length") && !scoped.Contains("removed element"));
                }

                // Room for one answer only, so the choice shows which section was bound.
                var legacy = FocusRetention.PreferBestAnswer(reference, FocusRetention.Fill(reference, string.Empty, 48, query), 48, query);
                assert($"legacy focus binds return value to its method ({prefix}push, {query})",
                    legacy.Contains("new length") && !legacy.Contains("removed element"));
                var shrunk = FocusRetention.Shrink(reference, 48, query);
                assert($"legacy shrink binds return value to its method ({prefix}push, {query})",
                    shrunk.Contains("new length") && !shrunk.Contains("removed element"));
            }

            var both = Compile(reference, "What do pop() and push() return", 300).Markdown;
            assert($"passage focus keeps return values of both methods ({prefix})", both.Contains("new length") && both.Contains("removed element"));
        }

        assert("return verb matches whole words",
            new[] { "returns a value", "`push()` Returned it", "returning", "Метод возвращает число", "возвращаемое значение" }.All(FocusRetention.ContainsReturnVerb));
        assert("return verb ignores identifiers and longer words",
            new[] { "returnValue", "return_code", "nonreturning", "returnCode", "returnable" }.All(text => !FocusRetention.ContainsReturnVerb(text)));

        var emoji = $"# Emoji\n\n{Filler}\n\n{string.Concat(Enumerable.Repeat("😀rocket😀", 400))}\n\n{string.Concat(Enumerable.Repeat("😀", 300))} rocket {string.Concat(Enumerable.Repeat("🚀", 300))}";
        foreach (var budget in new[] { 64, 100, 128, 300 })
        {
            var cut = Compile(emoji, "rocket", budget);
            assert($"passage focus cut is safe at {budget}", cut.TokensEstimated <= budget && Utf16Boundary.IsWellFormed(cut.Markdown));
        }
    }

    private static TranscodeCompileResult Compile(string markdown, string query, int budget) =>
        TranscodeCompiler.Apply(markdown, new OccamTranscodeOptions { MaxTokens = budget, FitMarkdown = true, FocusQuery = query });
}
