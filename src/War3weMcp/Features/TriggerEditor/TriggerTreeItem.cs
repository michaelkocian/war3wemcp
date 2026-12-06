namespace War3weMcp.Features.TriggerEditor;

/// <summary>What a Trigger Editor tree item is, told apart by the panel the editor shows for it.</summary>
internal enum TriggerItemKind
{
    /// <summary>The root: the map's own custom script code.</summary>
    Map,
    /// <summary>A folder.</summary>
    Category,
    /// <summary>A custom script (code box without "Initially On").</summary>
    Script,
    /// <summary>A GUI or custom-text trigger.</summary>
    Trigger,
    Comment,
    Variable,
}

/// <summary>
/// One item of the Trigger Editor tree.
/// </summary>
/// <param name="Name">The tree label.</param>
/// <param name="Key">"Category/Name"; the map root's key is its own name.</param>
/// <param name="Kind">What the item is.</param>
/// <param name="TreeItem">The tree item handle.</param>
internal sealed record TriggerTreeItem(string Name, string Key, TriggerItemKind Kind, long TreeItem);
