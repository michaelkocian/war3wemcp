namespace War3weMcp.Extensions;

public static class DictionaryExtensions
{
    /// <summary>Increments the count stored under <paramref name="key"/> and returns the new count.</summary>
    public static int Increment<TKey>(this Dictionary<TKey, int> counts, TKey key) where TKey : notnull
    {
        counts.TryGetValue(key, out var count);
        counts[key] = ++count;
        return count;
    }
}
