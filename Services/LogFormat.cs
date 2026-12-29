namespace UltimateLogViewer.Services;

public enum LogLineTone
{
    Normal,
    Warning,
    Error,
}

/// <summary>
/// Text helpers for the log viewer: level colors and the search inside one log.
/// </summary>
public static class LogFormat
{
    private static readonly string[] ErrorTokens = { "error", "fatal", "critical", "exception", "fail" };
    private static readonly string[] WarningTokens = { "warn" };

    public static LogLineTone ClassifyLine(ReadOnlySpan<char> line)
    {
        if (ContainsAny(line, ErrorTokens))
        {
            return LogLineTone.Error;
        }

        if (ContainsAny(line, WarningTokens))
        {
            return LogLineTone.Warning;
        }

        return LogLineTone.Normal;
    }

    public static (List<int> Offsets, bool Truncated) FindMatches(string? text, string? query, int maxMatches)
    {
        var offsets = new List<int>();
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query) || maxMatches <= 0)
        {
            return (offsets, false);
        }

        int index = 0;
        bool truncated = false;
        while (index <= text.Length - query.Length)
        {
            int found = text.IndexOf(query, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                break;
            }

            if (offsets.Count >= maxMatches)
            {
                truncated = true;
                break;
            }

            offsets.Add(found);
            index = found + query.Length;
        }

        return (offsets, truncated);
    }

    private static bool ContainsAny(ReadOnlySpan<char> line, string[] tokens)
    {
        foreach (string token in tokens)
        {
            if (line.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
