using OccamMcp.Core.Transport;

namespace OccamMcp.Core.Receipts;

/// <summary>
/// Gate for Receipt v1 signing. Default <c>off</c> (evidence is not the product masthead).
/// Explicit <c>OCCAM_RECEIPTS=1|on|true</c> enables; <c>off|0|false</c> disables.
/// When unset, signing follows <c>OCCAM_EVIDENCE_MCP=1</c>.
/// </summary>
public static class ReceiptsPolicy
{
    public static bool Enabled()
    {
        var v = Environment.GetEnvironmentVariable("OCCAM_RECEIPTS");
        if (v is null)
        {
            return OccamOptInTools.EvidenceEnabled();
        }

        if (v.Equals("off", StringComparison.OrdinalIgnoreCase)
            || v == "0"
            || v.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (v.Equals("on", StringComparison.OrdinalIgnoreCase)
            || v == "1"
            || v.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Unknown value: fail closed (no signing).
        return false;
    }
}
