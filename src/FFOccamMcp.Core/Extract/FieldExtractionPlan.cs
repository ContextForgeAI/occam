namespace OccamMcp.Core.Extract;

public sealed class FieldSpec
{
    public string Selector { get; init; } = string.Empty;
    public string Attribute { get; init; } = "text";
    public bool Multiple { get; init; }
    public int? Divide { get; init; }
    /// <summary>JSON path for <c>attr="json"</c> sources, or relative path inside a JSON record.</summary>
    public string? Path { get; init; }
    public IReadOnlyList<string>? Transforms { get; init; }
    public string? Unit { get; init; }

    /// <summary>Effective transform list: explicit <see cref="Transforms"/>, else legacy <see cref="Divide"/>.</summary>
    public IReadOnlyList<string> EffectiveTransforms =>
        Transforms ?? (Divide is > 1 ? ["parse_number", $"divide:{Divide}"] : []);
}

/// <summary>Repeated block (<c>knowledge_schema.&lt;class&gt;.records</c>) → flat records.</summary>
public sealed class RecordsSpec
{
    /// <summary>JSON source element selector (with <see cref="SourcePath"/>), when not CSS row mode.</summary>
    public string? SourceSelector { get; init; }
    public string? SourcePath { get; init; }
    /// <summary>CSS row mode: one record per matching element.</summary>
    public string? BaseSelector { get; init; }
    public string? Key { get; init; }
    public required IReadOnlyDictionary<string, FieldSpec> Fields { get; init; }
}

public sealed class FieldExtractionPlan
{
    public required IReadOnlyDictionary<string, FieldSpec> Fields { get; init; }
    public string? BaseSelector { get; init; }
    public RecordsSpec? Records { get; init; }
    public bool RowMode => !string.IsNullOrWhiteSpace(BaseSelector);
    public IReadOnlyList<string> Required => Fields.Keys.ToList();
}
