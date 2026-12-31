using OccamMcp.Core.Configuration;

namespace OccamMcp.Core.Transport;

/// <summary>
/// Role-scoped MCP tool surface via <c>OCCAM_PROFILE</c>. Default <see cref="Reader"/> exposes
/// five day-to-day web tools (+ capabilities); <see cref="Full"/> keeps the core catalog.
/// Evidence tools (<c>occam_verify</c> / canary) are env-gated via <c>OCCAM_EVIDENCE_MCP</c>, not profiles.
/// </summary>
public static class OccamToolProfile
{
    public const string Full = "full";
    public const string Reader = "reader";
    public const string Researcher = "researcher";
    public const string Auditor = "auditor";

    /// <summary>
    /// One tool. The surface a client assessed as <see cref="Exam.AgentTier.Weak"/> sees: there is
    /// nothing to select between, so tool-selection failure is impossible by construction.
    /// </summary>
    public const string Minimal = "minimal";

    /// <summary>
    /// Three tools — read one page, read several, find pages. The surface for
    /// <see cref="Exam.AgentTier.Medium"/>.
    /// </summary>
    public const string Basic = "basic";

    private static readonly string[] MinimalTools =
    [
        "occam",
    ];

    /// <summary>
    /// Read one page, read several, find pages. <c>occam_client_capabilities</c> is deliberately
    /// absent: declaring a context budget is valuable, but for a narrow surface it is one more tool
    /// to pick wrong, and an operator can set <c>OCCAM_CLIENT_CONTEXT_TOKENS</c> instead.
    /// </summary>
    private static readonly string[] BasicTools =
    [
        "occam",
        "occam_digest",
        "occam_search",
    ];

    /// <summary>
    /// Slim default: capabilities + five web actions (read, search, digest, map, crawl).
    /// Full-knob transcode / probe / extract / playbooks / evidence stay off this surface.
    /// </summary>
    private static readonly string[] ReaderTools =
    [
        "occam_client_capabilities",
        "occam",
        "occam_search",
        "occam_digest",
        "occam_map",
        "occam_crawl",
    ];

    private static readonly string[] ResearcherExtra =
    [
        "occam_transcode",
        "occam_probe",
        "occam_extract_knowledge",
        "occam_claim_check",
    ];

    private static readonly string[] AuditorExtra =
    [
        "occam_attest",
        "occam_dataset_export",
        "occam_playbook_lint",
    ];

    /// <summary>
    /// Hard lock: <c>OCCAM_PROFILE_LOCK=1</c> freezes the session surface (exam +
    /// <c>occam_client_capabilities(profile=…)</c> cannot change it). Boot default remains
    /// <c>OCCAM_PROFILE</c> / reader — setting the env alone no longer pins (Hermes can widen
    /// at runtime without restarting the MCP host).
    /// </summary>
    public static bool IsLocked() =>
        OccamEnvironment.GetFlag("OCCAM_PROFILE_LOCK", defaultValue: false);

    /// <summary>Alias of <see cref="IsLocked"/> for exam / older call sites.</summary>
    public static bool IsPinned() => IsLocked();

    /// <summary>Resolved boot profile id: <c>full</c> | <c>reader</c> | <c>researcher</c> | <c>auditor</c> | …</summary>
    public static string Resolve()
    {
        var raw = OccamEnvironment.Get("OCCAM_PROFILE");
        if (string.IsNullOrWhiteSpace(raw))
        {
            // Default surface is slim reader — power tools via researcher/full or env gates.
            return Reader;
        }

        if (TryNormalize(raw, out var normalized))
        {
            return normalized;
        }

        Console.Error.WriteLine(
            $"[occam.config] OCCAM_PROFILE='{raw}' is not minimal|basic|reader|researcher|auditor|full — using default reader.");
        return Reader;
    }

    /// <summary>Normalize a profile id from env or tool args. Returns false when unknown.</summary>
    public static bool TryNormalize(string? raw, out string profile)
    {
        profile = Reader;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var normalized = raw.Trim().ToLowerInvariant();
        if (normalized is Full or Reader or Researcher or Auditor or Minimal or Basic)
        {
            profile = normalized;
            return true;
        }

        return false;
    }

    /// <summary>Core tool names exposed for the active (or given) profile (excludes env-gated opt-ins).</summary>
    public static string[] GetExposedToolNames(string? profile = null)
    {
        var id = string.IsNullOrWhiteSpace(profile) ? Resolve() : profile.Trim().ToLowerInvariant();
        return id switch
        {
            Minimal => (string[])MinimalTools.Clone(),
            Basic => (string[])BasicTools.Clone(),
            Reader => (string[])ReaderTools.Clone(),
            Researcher => Concat(ReaderTools, ResearcherExtra),
            Auditor => Concat(ReaderTools, ResearcherExtra, AuditorExtra),
            _ => (string[])OccamMcpServerRegistration.OccamToolNames.Clone(),
        };
    }

    public static bool IsExposed(string toolName, string? profile = null)
    {
        var names = GetExposedToolNames(profile);
        for (var i = 0; i < names.Length; i++)
        {
            if (string.Equals(names[i], toolName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string[] Concat(params string[][] parts)
    {
        var total = 0;
        foreach (var p in parts)
        {
            total += p.Length;
        }

        var result = new string[total];
        var offset = 0;
        foreach (var p in parts)
        {
            Array.Copy(p, 0, result, offset, p.Length);
            offset += p.Length;
        }

        return result;
    }
}
