namespace OccamMcp.Core.Extract;

/// <summary>
/// Validator for the closed JSON path grammar used by <c>attr="json"</c> fields: dot segments,
/// <c>[N]</c>, <c>[*]</c>, <c>[key=value]</c>; max 32 tokens. Resolution lives in
/// <c>workers/css-extract/lib/json-path.mjs</c>.
/// </summary>
public static class JsonPathGrammar
{
    public const int MaxTokens = 32;

    public static bool TryValidate(string? path, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "path is empty";
            return false;
        }

        var tokens = 0;
        foreach (var segment in path.Split('.'))
        {
            if (segment.Length == 0)
            {
                error = "empty path segment";
                return false;
            }

            var open = segment.IndexOf('[');
            var name = open < 0 ? segment : segment[..open];
            if (name.Length > 0)
            {
                if (!IsName(name))
                {
                    error = $"invalid key \"{name}\"";
                    return false;
                }

                tokens++;
            }

            var rest = open < 0 ? string.Empty : segment[open..];
            while (rest.Length > 0)
            {
                var close = rest.IndexOf(']');
                if (rest[0] != '[' || close < 0)
                {
                    error = $"invalid bracket in \"{segment}\"";
                    return false;
                }

                var inner = rest[1..close];
                if (!IsBracket(inner))
                {
                    error = $"invalid bracket \"[{inner}]\"";
                    return false;
                }

                tokens++;
                rest = rest[(close + 1)..];
            }

            if (tokens > MaxTokens)
            {
                error = $"path exceeds {MaxTokens} tokens";
                return false;
            }
        }

        return true;
    }

    private static bool IsName(string s) => s.Length > 0 && s.IndexOfAny(['.', '[', ']', '=']) < 0;

    private static bool IsBracket(string inner)
    {
        if (inner == "*" || (inner.Length > 0 && inner.All(char.IsAsciiDigit)))
        {
            return true;
        }

        var eq = inner.IndexOf('=');
        if (eq <= 0 || eq == inner.Length - 1)
        {
            return false;
        }

        var value = inner[(eq + 1)..];
        return IsName(inner[..eq]) && !value.Contains('=');
    }
}
