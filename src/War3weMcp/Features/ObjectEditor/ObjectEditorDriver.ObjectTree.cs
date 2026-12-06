using System.Text.RegularExpressions;
using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Controls;
using War3weMcp.Shared.Timing;

namespace War3weMcp.Features.ObjectEditor;

internal sealed partial class ObjectEditorDriver
{
    /// <summary>{tab: objects in display order}.</summary>
    private readonly Dictionary<int, List<EditorObject>> objectsByTab = [];
    /// <summary>{old tree item: new} for objects an edit moved to another folder.</summary>
    private readonly Dictionary<long, long> movedTreeItems = [];

    [GeneratedRegex(@" \(\d+\)$")]
    private static partial Regex FolderCountSuffix();

    private void ForgetObjects() => objectsByTab.Remove(CurrentTab);

    /// <summary>
    /// Every leaf object of the current tab in display order. Read from comctl32's TREEITEM
    /// structures in memory: a message per item would take about 10 ms, 30 s for a full tree.
    /// Cached per tab.
    /// </summary>
    public List<EditorObject> GetObjects()
    {
        var tab = CurrentTab;
        if (objectsByTab.TryGetValue(tab, out var cached))
        {
            return cached;
        }
        var leaves = new List<(string Name, long TreeItem, List<string> FolderPath)>();
        var tree = GetTree();
        CollectLeaves(tree, tree.GetRoot(), [], leaves);

        var keyCounts = new Dictionary<string, int>();
        var nameCounts = new Dictionary<string, int>();
        var keyed = new List<(string Name, List<string> FolderPath, string Key, long TreeItem)>();
        foreach (var (name, treeItem, folderPath) in leaves)
        {
            var keyFolders = folderPath.Count > 0 && folderPath[0] == EditorObject.StandardFolder ? folderPath.Skip(1) : folderPath;
            var key = string.Join('/', keyFolders.Append(name));
            var occurrence = keyCounts.Increment(key);
            if (occurrence > 1)
            {
                key += $"#{occurrence}";
            }
            nameCounts.Increment(name);
            keyed.Add((name, folderPath, key, treeItem));
        }
        var objects = keyed
            .Select(entry => new EditorObject(entry.Name, entry.FolderPath, entry.Key,
                nameCounts[entry.Name] == 1 ? entry.Name : entry.Key, entry.TreeItem))
            .ToList();
        objectsByTab[tab] = objects;
        return objects;
    }

    /// <summary>
    /// Collects (name, tree item, folder path) of every leaf below <paramref name="treeItem"/>'s
    /// siblings. A childless node labelled like a folder ("Units (4)") is a folder whose children
    /// the editor has not inserted (collapsed, or left stale after an interrupted paste): it is
    /// expanded once, and skipped if still empty — reading an id from it fails the whole tab.
    /// Labels are trimmed: a fresh custom copy reads "name " (an empty editor suffix).
    /// </summary>
    private static void CollectLeaves(RemoteTreeView tree, long treeItem, List<string> folderPath,
        List<(string Name, long TreeItem, List<string> FolderPath)> leaves)
    {
        while (treeItem != 0)
        {
            var node = tree.ReadNode(treeItem);
            var label = tree.GetText(node);
            if (node.FirstChild == 0 && folderPath.Count > 0 && FolderCountSuffix().IsMatch(label))
            {
                tree.Expand(treeItem);
                node = tree.ReadNode(treeItem);
            }
            if (node.FirstChild != 0)
            {
                var folder = FolderCountSuffix().Replace(label, "");                        // "Orc (90)" -> "Orc"
                var folderName = folderPath.Count > 0 ? folder : folder.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";       // "Standard Items" -> "Standard"
                CollectLeaves(tree, node.FirstChild, [.. folderPath, folderName], leaves);
            }
            else if (folderPath.Count > 0 && !FolderCountSuffix().IsMatch(label))           // an empty root folder is a leaf too
            {
                leaves.Add((label.Trim(), treeItem, folderPath));
            }
            treeItem = node.NextSibling;
        }
    }

    /// <summary>
    /// The tree item for a key, exact name (first occurrence: the standard object), or name
    /// substring. A miss re-reads the tree once (cheap), so new objects are found, and before
    /// any substring match, so a new "Epicenter" is not mistaken for a cached "Epicenter Slow".
    /// </summary>
    public long FindObject(string reference) =>
        TryFindObject(reference, exactOnly: false) ?? throw new EditorException($"No object matching '{reference}'.");

    /// <summary>As <see cref="FindObject"/>, or null on a miss; <paramref name="exactOnly"/>: no substring match.</summary>
    public long? TryFindObject(string reference, bool exactOnly)
    {
        var trimmed = reference.Trim();
        Func<EditorObject, bool>[] exactTests =
        [
            editorObject => editorObject.Key == reference,
            editorObject => editorObject.Name == reference,
            editorObject => editorObject.Name.Trim() == trimmed,
        ];
        Func<EditorObject, bool>[] substringTests = exactOnly ? [] : [editorObject => editorObject.Name.ContainsIgnoringCase(trimmed)];
        foreach (var (tests, rereadFirst) in new[] { (exactTests, false), (exactTests, true), (substringTests, false) })
        {
            if (rereadFirst)
            {
                ForgetObjects();
            }
            var objects = GetObjects();
            foreach (var test in tests)
            {
                var hit = objects.FirstOrDefault(test);
                if (hit is not null)
                {
                    return hit.TreeItem;
                }
            }
        }
        return null;
    }

    /// <summary>The object for a tree item, as currently known, or null.</summary>
    public EditorObject? GetObject(long treeItem) => GetObjects().FirstOrDefault(editorObject => editorObject.TreeItem == treeItem);

    /// <summary>Labels of every object of the tab, sorted.</summary>
    public List<string> ListObjects() =>
        GetObjects().Select(editorObject => editorObject.Label).Distinct().Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// Objects matching every criterion, in display order. Category terms and the name are
    /// applied first; a field condition reads a field per object (about 20 ms each).
    /// </summary>
    public List<EditorObject> Select(string category, string name, IReadOnlyDictionary<string, string>? conditions)
    {
        var selected = GetObjects().Where(editorObject => name.Length == 0 || editorObject.Name.ContainsIgnoringCase(name)).ToList();
        foreach (var term in ObjectFilters.ParseCategoryTerms(category))
        {
            selected = selected.Where(editorObject => ObjectFilters.MatchesCategoryTerm(editorObject, term)).ToList();
        }
        foreach (var (field, condition) in conditions ?? new Dictionary<string, string>())
        {
            selected = selected.Where(editorObject => ObjectFilters.SatisfiesCondition(GetField(editorObject.TreeItem, field), condition)).ToList();
        }
        return selected;
    }

    /// <summary>Selects an object (following move redirects) and returns its current tree item.</summary>
    private long SelectObject(long treeItem)
    {
        ToolCancellation.ThrowIfCancelled();                     // every per-object step passes here
        var current = ResolveMoved(treeItem);
        GetTree().Select(current);                               // synchronous: the field list is updated on return
        return current;
    }

    /// <summary>
    /// Some edits move the object to another folder (e.g. clearing Hero Ability), which rebuilds
    /// that subtree under new handles. The editor keeps the object selected, so the caret is its
    /// new handle; later calls with the old handle are redirected.
    /// </summary>
    private void TrackMove(long treeItem)
    {
        var caret = GetTree().GetCaret();
        if (caret != 0 && caret != treeItem)
        {
            movedTreeItems.Remove(caret);                        // a reused handle is live again
            movedTreeItems[treeItem] = caret;
            ForgetObjects();
        }
    }

    /// <summary>Follows move redirects to an object's current handle; cycle-safe, as the editor reuses handles.</summary>
    private long ResolveMoved(long treeItem)
    {
        var visited = new HashSet<long>();
        while (movedTreeItems.TryGetValue(treeItem, out var next) && visited.Add(treeItem))
        {
            treeItem = next;
        }
        return treeItem;
    }
}
