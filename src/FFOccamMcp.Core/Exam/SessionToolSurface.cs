using OccamMcp.Core.Transport;

namespace OccamMcp.Core.Exam;

/// <summary>
/// Session-scoped tool surface for the MCP process. Boot profile comes from <c>OCCAM_PROFILE</c>
/// (default reader). Agents widen/narrow via <c>occam_client_capabilities(profile=…)</c> without
/// restart; exam submit may also change the surface unless <c>OCCAM_PROFILE_LOCK=1</c>.
/// </summary>
public sealed class SessionToolSurface
{
    /// <summary>Opt-in MCP exam submit tool — always visible while the feature flag is on.</summary>
    public const string ExamSubmitToolName = "occam_exam_submit";

    private readonly object _gate = new();
    private string _profileId;
    private int _generation;

    public SessionToolSurface(string initialProfile, bool isPinned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(initialProfile);
        _profileId = initialProfile.Trim().ToLowerInvariant();
        IsPinned = isPinned;
    }

    /// <summary>True when <c>OCCAM_PROFILE_LOCK=1</c> — exam and runtime profile switches are no-ops.</summary>
    public bool IsPinned { get; }

    /// <summary>Active profile id (<c>minimal|basic|reader|…</c>).</summary>
    public string ProfileId
    {
        get
        {
            lock (_gate)
            {
                return _profileId;
            }
        }
    }

    /// <summary>Increments when the advertised surface actually changes.</summary>
    public int Generation
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="toolName"/> is advertised / callable under the current surface.
    /// The exam submit tool stays reachable so a weak agent can re-submit.
    /// </summary>
    public bool IsExposed(string toolName)
    {
        // Env-gated tools are registered outside the profile catalog; advertise them when enabled.
        if (OccamOptInTools.IsOptInTool(toolName))
        {
            return OccamOptInTools.IsEnabled(toolName);
        }

        string profile;
        lock (_gate)
        {
            profile = _profileId;
        }

        return OccamToolProfile.IsExposed(toolName, profile);
    }

    /// <summary>
    /// Applies a tier-derived profile. No-op when locked or when the profile is unchanged.
    /// </summary>
    /// <returns><c>true</c> when the surface changed (caller should send <c>list_changed</c>).</returns>
    public bool TryApplyExamTier(AgentTier tier)
    {
        if (IsPinned)
        {
            return false;
        }

        return TryApplyProfile(ExamScoring.ProfileFor(tier));
    }

    /// <summary>
    /// Runtime profile switch (Hermes / agents). No-op when locked or unchanged.
    /// </summary>
    /// <returns><c>true</c> when the surface changed (caller should send <c>list_changed</c>).</returns>
    public bool TryApplyProfile(string profileId)
    {
        if (IsPinned)
        {
            return false;
        }

        if (!OccamToolProfile.TryNormalize(profileId, out var next))
        {
            return false;
        }

        lock (_gate)
        {
            if (string.Equals(_profileId, next, StringComparison.Ordinal))
            {
                return false;
            }

            _profileId = next;
            _generation++;
            return true;
        }
    }

    /// <summary>Snapshot of exposed core tool names (excludes the opt-in exam submit tool).</summary>
    public string[] GetExposedCoreToolNames()
    {
        string profile;
        lock (_gate)
        {
            profile = _profileId;
        }

        return OccamToolProfile.GetExposedToolNames(profile);
    }
}
