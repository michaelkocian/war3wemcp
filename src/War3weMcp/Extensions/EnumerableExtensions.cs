namespace War3weMcp.Extensions;

public static class EnumerableExtensions
{
    /// <summary>Like ToDictionary, but a repeated key keeps the last value instead of throwing.</summary>
    public static Dictionary<TKey, TValue> ToDictionaryLastWins<TSource, TKey, TValue>(this IEnumerable<TSource> source,
        Func<TSource, TKey> keySelector, Func<TSource, TValue> valueSelector) where TKey : notnull
    {
        var dictionary = new Dictionary<TKey, TValue>();
        foreach (var item in source)
        {
            dictionary[keySelector(item)] = valueSelector(item);
        }
        return dictionary;
    }
}
