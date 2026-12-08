using OccamMcp.Core.Configuration;

namespace OccamMcp.Core.Transport;

/// <summary>
/// Env-gated MCP tools registered outside <see cref="OccamMcpServerRegistration.OccamToolNames"/>.
/// When enabled, <see cref="Exam.SessionToolSurface"/> must advertise them or list/call filters hide them.
/// </summary>
public static class OccamOptInTools
{
    public const string EvidenceFlag = "OCCAM_EVIDENCE_MCP";

    public static bool EvidenceEnabled() =>
        OccamEnvironment.GetFlag(EvidenceFlag, defaultValue: false);

    public static bool IsOptInTool(string toolName) =>
        toolName switch
        {
            "occam_verify" or "occam_canary_issue" or "occam_canary_verify" => true,
            "occam_watch" => true,
            "occam_crosscheck" => true,
            "occam_failure_atlas" => true,
            "occam_batch_submit" or "occam_batch_status" or "occam_batch_results" => true,
            "occam_browser_interact" => true,
            "occam_crawl" => true,
            "occam_exam_submit" => true,
            _ => false,
        };

    /// <summary>True when the tool is registered for this process (env flag on).</summary>
    public static bool IsEnabled(string toolName) =>
        toolName switch
        {
            "occam_verify" or "occam_canary_issue" or "occam_canary_verify" => EvidenceEnabled(),
            "occam_watch" => OccamEnvironment.GetFlag("OCCAM_WATCH_MCP", defaultValue: false),
            "occam_crosscheck" => OccamEnvironment.GetFlag("OCCAM_CONSENSUS_MCP", defaultValue: false),
            "occam_failure_atlas" => OccamEnvironment.GetFlag("OCCAM_ATLAS_MCP", defaultValue: false),
            "occam_batch_submit" or "occam_batch_status" or "occam_batch_results" =>
                OccamEnvironment.GetFlag("OCCAM_BATCH_MCP", defaultValue: false),
            "occam_browser_interact" =>
                OccamEnvironment.GetFlag("OCCAM_BROWSER_ACTIONS_MCP", defaultValue: false),
            "occam_crawl" => OccamEnvironment.GetFlag("OCCAM_CRAWL_MCP", defaultValue: false),
            "occam_exam_submit" => OccamEnvironment.GetFlag("OCCAM_EXAM_MCP", defaultValue: false),
            _ => false,
        };
}
