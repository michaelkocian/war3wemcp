using System.Globalization;
using System.Text.RegularExpressions;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>The rules behind a selection: category terms against tree folders, and field conditions.</summary>
internal static partial class ObjectFilters
{
    [GeneratedRegex(@"^\s*(>=|<=|!=|!~|>|<|=|~)?\s*(.*)$", RegexOptions.Singleline)]
    private static partial Regex ConditionPattern();

    /// <summary>
    /// The category terms of a selection: comma-separated, each "a|b" (either) or "!a" (not).
    /// </summary>
    public static List<string> ParseCategoryTerms(string category) =>
        category.Split(',').Where(term => term.Trim().Length > 0).ToList();

    /// <summary>
    /// True if a term holds for an object: one of its folders is named by an alternative of the
    /// term (plurals and "Neutral - X" -> "x" normalized), negated by a leading "!".
    /// </summary>
    public static bool MatchesCategoryTerm(EditorObject editorObject, string term)
    {
        var trimmed = term.Trim();
        var negated = trimmed.StartsWith('!');
        var alternatives = trimmed.TrimStart('!').Split('|').Select(NormalizeWord).ToHashSet();
        var anyFolderMatches = editorObject.FolderPath.Any(folder =>
            alternatives.Contains(NormalizeWord(folder))
            || alternatives.Contains(NormalizeWord(folder.Split(" - ")[^1])));
        return anyFolderMatches != negated;
    }

    /// <summary>Lower case, singular: "Heroes" -> "hero", "Night Elves" -> "night elf", "Units" -> "unit".</summary>
    public static string NormalizeWord(string word)
    {
        var normalized = word.Trim().ToLowerInvariant().Replace("elves", "elf").Replace('_', ' ');
        if (normalized.EndsWith("oes", StringComparison.Ordinal))
        {
            return normalized[..^2];
        }
        return normalized.EndsWith('s') && !normalized.EndsWith("ss", StringComparison.Ordinal)
            ? normalized[..^1]
            : normalized;
    }

    /// <summary>
    /// True if a field's shown value satisfies a condition: a plain value (equality, case
    /// insensitive) or "&lt;op&gt;value" with op one of &gt; &gt;= &lt; &lt;= = != ~ (contains) !~ (not contains).
    /// Numbers compare as numbers.
    /// </summary>
    public static bool SatisfiesCondition(string shownValue, string condition)
    {
        var match = ConditionPattern().Match(condition);
        var operation = match.Groups[1].Success ? match.Groups[1].Value : "=";
        var wanted = match.Groups[2].Value.Trim();
        var actualText = shownValue.Trim().ToLowerInvariant();
        var wantedText = wanted.ToLowerInvariant();
        switch (operation)
        {
            case "~":
                return actualText.Contains(wantedText, StringComparison.Ordinal);
            case "!~":
                return !actualText.Contains(wantedText, StringComparison.Ordinal);
        }
        int comparison;
        if (TryParseNumber(shownValue, out var actualNumber) && TryParseNumber(wanted, out var wantedNumber))
        {
            comparison = actualNumber.CompareTo(wantedNumber);
        }
        else
        {
            comparison = string.CompareOrdinal(actualText, wantedText);
        }
        return operation switch
        {
            "=" => comparison == 0,
            "!=" => comparison != 0,
            ">" => comparison > 0,
            ">=" => comparison >= 0,
            "<" => comparison < 0,
            _ => comparison <= 0,
        };
    }

    public static bool TryParseNumber(string text, out double number) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
}
