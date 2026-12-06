using War3weMcp.Exceptions;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>The Object Editor's tabs, one per object type, in tab order.</summary>
internal static class ObjectType
{
    public static readonly IReadOnlyList<string> TabNames =
        ["units", "items", "destructibles", "doodads", "abilities", "buffs", "upgrades"];

    /// <summary>The tab index for a type name; its first four letters suffice ("unit", "abil").</summary>
    public static int ToTabIndex(string objectType)
    {
        var prefix = objectType.Trim().ToLowerInvariant();
        prefix = prefix[..Math.Min(prefix.Length, 4)];
        for (var index = 0; index < TabNames.Count; index++)
        {
            if (TabNames[index].StartsWith(prefix, StringComparison.Ordinal))
            {
                return index;
            }
        }
        throw new EditorException($"Unknown object type '{objectType}'; one of {string.Join(", ", TabNames)}.");
    }
}
