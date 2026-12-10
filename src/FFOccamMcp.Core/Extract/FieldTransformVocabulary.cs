using System.Globalization;

namespace OccamMcp.Core.Extract;

/// <summary>
/// Closed transform vocabulary for playbook fields. Mirrors
/// <c>workers/css-extract/lib/field-transforms.mjs</c> — keep both lists in sync.
/// </summary>
public static class FieldTransformVocabulary
{
    public const int MaxScale = 1_000_000_000;

    public static readonly IReadOnlyList<string> Names =
        ["trim", "parse_number", "divide", "multiply", "round", "lower", "upper", "absolute_url", "parse_date", "zero_to_null", "to_string"];

    public static bool TryValidate(string? spec, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(spec))
        {
            error = "transform is empty";
            return false;
        }

        var parts = spec.Trim().Split(':');
        var name = parts[0];
        if (parts.Length > 2 || !Names.Contains(name))
        {
            error = $"unknown transform \"{spec}\" (allowed: {string.Join(", ", Names)})";
            return false;
        }

        var arg = parts.Length == 2 ? parts[1] : null;
        switch (name)
        {
            case "divide" or "multiply":
                if (arg is null || !arg.All(char.IsAsciiDigit)
                    || !long.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                    || n < 1 || n > MaxScale)
                {
                    error = $"{name} needs a positive integer ≤ {MaxScale} (e.g. \"{name}:100\")";
                    return false;
                }

                return true;
            case "round":
                if (arg is not { Length: 1 } || arg[0] is < '0' or > '6')
                {
                    error = "round needs 0..6 decimals (e.g. \"round:2\")";
                    return false;
                }

                return true;
            default:
                if (arg is not null)
                {
                    error = $"{name} takes no argument";
                    return false;
                }

                return true;
        }
    }

    public static bool IsScaling(string spec) =>
        spec.StartsWith("divide:", StringComparison.Ordinal) || spec.StartsWith("multiply:", StringComparison.Ordinal);
}
