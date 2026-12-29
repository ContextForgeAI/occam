using OccamMcp.Core.Compile;

namespace OccamMcp.Core.Knowledge;

public enum MaterializationCompleteness
{
    Complete,
    Partial,
    Incomplete,
}

/// <summary>Internal truth state retained for the additive PR-F response mapping.</summary>
public sealed record MaterializationAssessment(
    FocusMatchStatus Focus,
    MaterializationCompleteness Completeness,
    string? IncompleteReason = null,
    int? SuggestedMinTokens = null,
    int? SelectedAnswerUnitTokens = null,
    int PlannerRetries = 0);

public static class MaterializationAssessmentEvaluator
{
    public static MaterializationAssessment Evaluate(
        string sourceMarkdown,
        string compiledMarkdown,
        string? focusQuery,
        string? focusFragment,
        bool truncated,
        int? maxTokens = null)
    {
        if (string.IsNullOrWhiteSpace(focusQuery) && string.IsNullOrWhiteSpace(focusFragment))
        {
            return new MaterializationAssessment(
                FocusMatchStatus.Miss,
                truncated ? MaterializationCompleteness.Partial : MaterializationCompleteness.Complete);
        }

        var selection = SectionRanker.Select(SectionIndex.Build(sourceMarkdown), focusQuery, focusFragment);
        if (selection.Section is null)
        {
            return new MaterializationAssessment(
                FocusMatchStatus.Miss,
                MaterializationCompleteness.Incomplete,
                "source_missing");
        }

        var unit = AnswerUnitSelector.Select(selection.Section, focusQuery, focusFragment);
        var retained = unit is not null && ContainsUnit(compiledMarkdown, unit.Text);
        if (!retained)
        {
            return new MaterializationAssessment(
                selection.Status,
                MaterializationCompleteness.Incomplete,
                truncated ? "focus_body_truncated" : "focus_body_filtered",
                !truncated || unit is null ? null : Math.Max(
                    (maxTokens ?? 0) + 1, Math.Max(ResponseBudgetPlanner.MinMarkdownTokens, unit.Tokens + 32)),
                unit?.Tokens);
        }

        return new MaterializationAssessment(
            selection.Status,
            truncated ? MaterializationCompleteness.Partial : MaterializationCompleteness.Complete,
            truncated ? "context_truncated" : null,
            SelectedAnswerUnitTokens: unit?.Tokens);
    }

    /// <summary>Judges a passage selection by the passage it ranked first.</summary>
    internal static MaterializationAssessment ForPassages(
        MaterializationAssessment sectionView,
        PassageSelection picked,
        int maxTokens)
    {
        var focus = sectionView.Focus == FocusMatchStatus.Hit || picked.Coverage >= 0.8
            ? FocusMatchStatus.Hit
            : FocusMatchStatus.Weak;
        return picked.AnswerClipped
            ? new MaterializationAssessment(
                focus,
                MaterializationCompleteness.Incomplete,
                "focus_body_truncated",
                Math.Max(maxTokens + 1, Math.Max(ResponseBudgetPlanner.MinMarkdownTokens, picked.AnswerTokens + 32)),
                picked.AnswerTokens)
            : new MaterializationAssessment(
                focus,
                MaterializationCompleteness.Partial,
                "context_truncated",
                SelectedAnswerUnitTokens: picked.AnswerTokens);
    }

    private static bool ContainsUnit(string compiled, string unit) =>
        AnswerUnitSelector.SplitBlocks(unit)
            .Where(block => !block.StartsWith('#'))
            .All(block => compiled.Contains(block, StringComparison.Ordinal));
}
