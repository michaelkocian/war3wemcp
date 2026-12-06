namespace War3weMcp.Extensions;

public static class StringExtensions
{
    public static bool ContainsIgnoringCase(this string text, string part) =>
        text.Contains(part, StringComparison.OrdinalIgnoreCase);

    public static bool EqualsIgnoringCase(this string text, string other) =>
        string.Equals(text, other, StringComparison.OrdinalIgnoreCase);

    public static bool StartsWithIgnoringCase(this string text, string prefix) =>
        text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>"\r\n" and "\r" become "\n".</summary>
    public static string ToUnixLineEndings(this string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>Every line break becomes "\r\n", as Windows edit controls expect.</summary>
    public static string ToWindowsLineEndings(this string text) =>
        text.ToUnixLineEndings().Replace("\n", "\r\n");

    /// <summary>The comma-separated entries of a value, trimmed, empty ones dropped.</summary>
    public static List<string> SplitCommaSeparated(this string text) =>
        text.Split(',').Select(entry => entry.Trim()).Where(entry => entry.Length > 0).ToList();

    /// <summary>The text cut to <paramref name="maximumLength"/> characters.</summary>
    public static string Truncate(this string text, int maximumLength) =>
        text.Length <= maximumLength ? text : text[..maximumLength];

    /// <summary>The text in single quotes, as error messages show names.</summary>
    public static string Quoted(this string text) => $"'{text}'";
}
