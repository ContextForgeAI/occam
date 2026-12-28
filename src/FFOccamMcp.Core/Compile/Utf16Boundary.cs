namespace OccamMcp.Core.Compile;

/// <summary>UTF-16 cut helpers so a prefix or suffix never ends inside a surrogate pair.</summary>
internal static class Utf16Boundary
{
    public static int PrefixLength(string text, int length)
    {
        if (string.IsNullOrEmpty(text) || length <= 0)
        {
            return 0;
        }

        if (length >= text.Length)
        {
            return text.Length;
        }

        if (char.IsHighSurrogate(text[length - 1]) && char.IsLowSurrogate(text[length]))
        {
            return length - 1;
        }

        return length;
    }

    public static int SuffixStart(string text, int start)
    {
        if (string.IsNullOrEmpty(text) || start <= 0)
        {
            return 0;
        }

        if (start >= text.Length)
        {
            return text.Length;
        }

        if (char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
        {
            return start - 1;
        }

        return start;
    }

    public static bool IsWellFormed(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static string DropUnpairedSurrogates(string text)
    {
        if (string.IsNullOrEmpty(text) || IsWellFormed(text))
        {
            return text;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    builder.Append(text[i]);
                    builder.Append(text[i + 1]);
                    i++;
                }

                continue;
            }

            if (!char.IsLowSurrogate(text[i]))
            {
                builder.Append(text[i]);
            }
        }

        return builder.ToString();
    }
}
