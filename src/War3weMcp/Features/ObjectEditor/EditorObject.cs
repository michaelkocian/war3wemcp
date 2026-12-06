namespace War3weMcp.Features.ObjectEditor;

/// <summary>
/// One object of the current tab's tree.
/// </summary>
/// <param name="Name">The tree label.</param>
/// <param name="FolderPath">Folder chain, e.g. ["Standard", "Orc", "Melee", "Units"].</param>
/// <param name="Key">Unique reference, e.g. "Orc/Melee/Units/Grunt" ("Custom/..." for custom objects;
/// "#2", "#3"... appended when a name repeats within one folder).</param>
/// <param name="Label">The plain name if it is unique on the tab, else the key.</param>
/// <param name="TreeItem">The tree item handle.</param>
internal sealed record EditorObject(string Name, IReadOnlyList<string> FolderPath, string Key, string Label, long TreeItem)
{
    public const string CustomFolder = "Custom";
    public const string StandardFolder = "Standard";

    public bool IsCustom => FolderPath.Count > 0 && FolderPath[0] == CustomFolder;
}
