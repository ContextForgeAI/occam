namespace OccamMcp.Core.Compile;

/// <summary>Fence-aware Markdown heading scan shared by the section index and omitted-section counts.</summary>
internal static class MarkdownStructure
{
    internal readonly record struct HeadingLine(int Start, int ContentStart, string Line);

    public static List<HeadingLine> FindHeadings(string markdown)
    {
        var headings = new List<HeadingLine>();
        if (string.IsNullOrEmpty(markdown))
        {
            return headings;
        }

        var lineStart = 0;
        char fenceChar = '\0';
        var fenceLength = 0;
        while (lineStart < markdown.Length)
        {
            var newline = markdown.IndexOf('\n', lineStart);
            var lineEnd = newline < 0 ? markdown.Length : newline;
            var line = markdown.AsSpan(lineStart, lineEnd - lineStart).TrimEnd('\r').ToString();
            if (TryReadFence(line, out var marker, out var length, out var closing))
            {
                if (fenceLength == 0)
                {
                    fenceChar = marker;
                    fenceLength = length;
                }
                else if (closing && marker == fenceChar && length >= fenceLength)
                {
                    fenceChar = '\0';
                    fenceLength = 0;
                }
            }
            else if (fenceLength == 0 && IsAtxHeading(line))
            {
                headings.Add(new HeadingLine(lineStart, newline < 0 ? lineEnd : newline + 1, line));
            }

            if (newline < 0)
            {
                break;
            }

            lineStart = newline + 1;
        }

        return headings;
    }

    public static int CountHeadings(string markdown) => FindHeadings(markdown).Count;

    private static bool IsAtxHeading(string line)
    {
        var i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ')
        {
            i++;
        }

        var marks = 0;
        while (i + marks < line.Length && line[i + marks] == '#')
        {
            marks++;
        }

        return marks is >= 1 and <= 6
            && i + marks < line.Length
            && char.IsWhiteSpace(line[i + marks]);
    }

    private static bool TryReadFence(string line, out char marker, out int length, out bool closing)
    {
        marker = '\0';
        length = 0;
        closing = false;
        var i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ')
        {
            i++;
        }

        if (i >= line.Length || line[i] is not ('`' or '~'))
        {
            return false;
        }

        marker = line[i];
        while (i + length < line.Length && line[i + length] == marker)
        {
            length++;
        }

        if (length < 3)
        {
            return false;
        }

        var rest = line[(i + length)..].Trim();
        if (marker == '`' && rest.Contains('`'))
        {
            return false;
        }

        closing = rest.Length == 0;
        return true;
    }
}
