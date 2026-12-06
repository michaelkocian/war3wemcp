namespace War3weMcp.Shared.Timing;

/// <summary>
/// Waiting for the editor, which answers asynchronously when a command opens or closes a window.
/// Every wait honors <see cref="ToolCancellation"/>.
/// </summary>
public static class Poll
{
    /// <summary>
    /// Calls <paramref name="probe"/> until it returns a non-default value or <paramref name="timeout"/>
    /// passes. Returns that value, or default on timeout.
    /// </summary>
    public static T? Until<T>(Func<T?> probe, TimeSpan timeout, TimeSpan interval)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            ToolCancellation.ThrowIfCancelled();
            var result = probe();
            if (!EqualityComparer<T>.Default.Equals(result, default) || DateTime.UtcNow >= deadline)
            {
                return result;
            }
            Sleep(interval);
        }
    }

    /// <summary>Waits until <paramref name="condition"/> holds. Returns false on timeout.</summary>
    public static bool Until(Func<bool> condition, TimeSpan timeout, TimeSpan interval)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            ToolCancellation.ThrowIfCancelled();
            if (condition())
            {
                return true;
            }
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }
            Sleep(interval);
        }
    }

    /// <summary>Sleeps, waking early (and throwing) if the running tool is cancelled.</summary>
    public static void Sleep(TimeSpan interval)
    {
        ToolCancellation.Current.WaitHandle.WaitOne(interval);
        ToolCancellation.ThrowIfCancelled();
    }
}
