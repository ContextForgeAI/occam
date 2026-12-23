namespace OccamMcp.Core.Workers;

/// <summary>
/// Optional per-attempt browser timeout. Used when HTTP already returned 403 and the
/// browser escalation should not spend the full render budget on the same wall.
/// </summary>
internal static class BrowserExtractTimeoutScope
{
    private static readonly AsyncLocal<int?> Current = new();

    public static int? ActiveMs => Current.Value;

    public static IDisposable Push(int timeoutMs)
    {
        var previous = Current.Value;
        Current.Value = timeoutMs;
        return new Pop(previous);
    }

    private sealed class Pop(int? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}
