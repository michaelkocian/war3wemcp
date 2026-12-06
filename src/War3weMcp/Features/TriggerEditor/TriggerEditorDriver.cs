using War3weMcp.Exceptions;
using War3weMcp.Extensions;
using War3weMcp.Shared.Controls;
using War3weMcp.Shared.Editor;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Timing;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.TriggerEditor;

/// <summary>
/// Drives the Trigger Editor's Lua custom scripts and folders. Its tree and script box are
/// standard controls driven with Win32 messages: no dialogs, no simulated keys. Only Lua custom
/// script items and the map's own custom script code are handled (GUI triggers and JASS are out
/// of scope); the map's script language must be Lua.
/// </summary>
internal sealed class TriggerEditorDriver(WorldEditorConnection connection)
{
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(30);

    private IntPtr triggerEditorWindow;
    /// <summary>The tree in display order, or null until read.</summary>
    private List<TriggerTreeItem>? items;
    /// <summary>
    /// {(tree item, lParam): kind}; classifying a leaf costs a selection. The editor reuses both
    /// after a paste or delete, so the cache is dropped whenever this driver changes the tree.
    /// </summary>
    private readonly Dictionary<(long, long), TriggerItemKind> kindsByParameter = [];

    // ---- window ----

    /// <summary>The Trigger Editor window, opened if needed. A new window drops the cached tree.</summary>
    public IntPtr GetWindow()
    {
        if (WindowInspector.Exists(triggerEditorWindow))
        {
            return triggerEditorWindow;
        }
        var window = connection.FindTopLevelWindow(TriggerEditorControl.WindowTitle);
        if (window == IntPtr.Zero)
        {
            WindowControl.PostCommand(connection.MainWindow, TriggerEditorCommand.Open);
            window = Poll.Until(() => connection.FindTopLevelWindow(TriggerEditorControl.WindowTitle), OpenTimeout, TimeSpan.FromMilliseconds(500));
            if (window == IntPtr.Zero)
            {
                throw new MapNotLoadedException("Trigger Editor");
            }
        }
        if (triggerEditorWindow != IntPtr.Zero)                  // reopened, or another map loaded
        {
            items = null;
            kindsByParameter.Clear();
        }
        triggerEditorWindow = window;
        return window;
    }

    private RemoteTreeView GetTree() => new(connection.Process, NativeMethods.GetDlgItem(GetWindow(), TriggerEditorControl.Tree));

    private IntPtr GetCodeBox() => NativeMethods.GetDlgItem(GetWindow(), TriggerEditorControl.CodeBox);

    /// <summary>
    /// Runs a Trigger Editor command. New/Clear/Enable act on the tree only while it has keyboard
    /// focus (else they silently do nothing); posted, since New opens a label edit.
    /// </summary>
    private void RunCommand(int command)
    {
        Poll.Sleep(TimeSpan.FromMilliseconds(100));             // a selected script's code box can take focus just after the selection
        FocusTree();
        if (command is TriggerEditorCommand.Paste or TriggerEditorCommand.Clear)
        {
            kindsByParameter.Clear();                            // the editor reuses item handles and lParams
        }
        WindowControl.PostCommand(GetWindow(), command);
    }

    private void FocusTree()
    {
        if (!WindowControl.Focus(GetTree().Handle))
        {
            throw new EditorException("Could not give keyboard focus to the Trigger Editor's tree, which commands that change the tree "
                                      + "(create, delete, rename, move, enable) need. Click the Trigger Editor window once and retry.");
        }
    }

    /// <summary>Drops the cached tree, so the next read picks up edits made by hand.</summary>
    public void ForgetItems() => items = null;

    // ---- tree ----

    /// <summary>
    /// What a tree item is, by the panel the editor shows for it. Items with children are
    /// categories; leaves are selected once to look.
    /// </summary>
    private TriggerItemKind ClassifyItem(long treeItem, long parameter, int depth, bool hasChildren)
    {
        if (depth == 0)
        {
            return TriggerItemKind.Map;
        }
        if (hasChildren)
        {
            return TriggerItemKind.Category;
        }
        if (!kindsByParameter.TryGetValue((treeItem, parameter), out var kind))
        {
            Select(treeItem);
            var window = GetWindow();
            bool IsShown(int controlId) => WindowInspector.IsVisible(NativeMethods.GetDlgItem(window, controlId));
            TriggerItemKind ReadKind() =>
                IsShown(TriggerEditorControl.VariableName) ? TriggerItemKind.Variable
                : IsShown(TriggerEditorControl.Functions) || IsShown(TriggerEditorControl.InitiallyOn) ? TriggerItemKind.Trigger
                : IsShown(TriggerEditorControl.CodeBox) ? TriggerItemKind.Script
                : IsShown(TriggerEditorControl.Comment) ? TriggerItemKind.Comment
                : TriggerItemKind.Category;
            // a freshly pasted item can show its panel a moment late: an empty panel is looked at again
            kind = ReadKind();
            if (kind == TriggerItemKind.Category)
            {
                Poll.Until(() => (kind = ReadKind()) != TriggerItemKind.Category, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(30));
            }
            if (kind != TriggerItemKind.Category)                // an empty folder is read again next time: it may be a slow panel
            {
                kindsByParameter[(treeItem, parameter)] = kind;
            }
        }
        return kind;
    }

    /// <summary>Every tree item in display order, read from the TREEITEM structures in memory. Cached.</summary>
    public List<TriggerTreeItem> GetItems()
    {
        if (items is null)
        {
            var tree = GetTree();
            var collected = new List<TriggerTreeItem>();
            CollectItems(tree, tree.GetRoot(), [], 0, collected);
            items = collected;
        }
        return items;
    }

    private void CollectItems(RemoteTreeView tree, long treeItem, List<string> path, int depth, List<TriggerTreeItem> collected)
    {
        while (treeItem != 0)
        {
            var node = tree.ReadNode(treeItem);
            var name = tree.GetText(node);
            var key = depth > 0 ? string.Join('/', path.Append(name)) : name;
            collected.Add(new TriggerTreeItem(name, key, ClassifyItem(treeItem, node.Parameter, depth, node.FirstChild != 0), treeItem));
            CollectItems(tree, node.FirstChild, depth > 0 ? [.. path, name] : [], depth + 1, collected);
            treeItem = node.NextSibling;
        }
    }

    /// <summary>
    /// The item for a key, exact name, or name substring (in that order) among <paramref name="kinds"/>.
    /// A miss re-reads the tree once, so items added by hand are found.
    /// </summary>
    public TriggerTreeItem Find(string reference, params TriggerItemKind[] kinds)
    {
        if (kinds.Length == 0)
        {
            kinds = [TriggerItemKind.Script, TriggerItemKind.Map];
        }
        Func<TriggerTreeItem, bool>[] tests =
        [
            item => item.Key == reference,
            item => item.Name == reference,
            item => item.Name.ContainsIgnoringCase(reference),
        ];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var candidates = GetItems().Where(item => kinds.Contains(item.Kind)).ToList();
            foreach (var test in tests)
            {
                var hit = candidates.FirstOrDefault(test);
                if (hit is not null)
                {
                    return hit;
                }
            }
            items = null;
        }
        throw new ItemNotFoundException($"No {string.Join('/', kinds.Select(kind => kind.ToString().ToLowerInvariant()))} matching '{reference}'.");
    }

    private RemoteTreeView Select(long treeItem)
    {
        var tree = GetTree();
        tree.EndLabelEdit();                                     // finish any pending rename
        tree.Select(treeItem);                                   // synchronous: the panel shows the item
        return tree;
    }

    /// <summary>Types a name into the tree's in-place label edit and commits it.</summary>
    private void CommitLabel(IntPtr labelEdit, string name)
    {
        WindowControl.SetText(labelEdit, name);
        GetTree().EndLabelEdit();
    }

    /// <summary>
    /// Creates an item with a New command and names it; returns its handle. The editor inserts it
    /// right after the selected item, or first inside a selected category.
    /// </summary>
    private long CreateItem(int command, long anchorTreeItem, string name) =>
        TryCreateItem(command, anchorTreeItem, name)
        ?? throw new EditorException("The Trigger Editor did not create the item.");

    /// <summary>
    /// <see cref="CreateItem"/>, or null when no label edit appeared. Selecting a script shows
    /// its code box, which can take keyboard focus after the selection returns; New then goes to
    /// the code box and does nothing, so focus is given to the tree only once the panel settled.
    /// </summary>
    private long? TryCreateItem(int command, long anchorTreeItem, string name)
    {
        var tree = Select(anchorTreeItem);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            Poll.Sleep(TimeSpan.FromMilliseconds(150));
            FocusTree();
            kindsByParameter.Clear();
            WindowControl.PostCommand(GetWindow(), command);
            var labelEdit = Poll.Until(tree.GetEditControl, TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(20));
            if (labelEdit != IntPtr.Zero)
            {
                CommitLabel(labelEdit, name);
                items = null;
                return tree.GetCaret();
            }
        }
        return null;
    }

    private TriggerTreeItem GetItem(long treeItem) =>
        GetItems().FirstOrDefault(item => item.TreeItem == treeItem)
        ?? throw new EditorException("The Trigger Editor tree changed unexpectedly; retry.");

    private TriggerTreeItem GetMapItem() =>
        GetItems().FirstOrDefault() ?? throw new EditorException("The Trigger Editor tree is empty; is a map loaded?");

    // ---- scripts ----

    /// <summary>The Lua code of a script, or of the map's custom script code (by the map's name).</summary>
    public string GetCode(string reference)
    {
        Select(Find(reference).TreeItem);
        return WindowControl.GetText(GetCodeBox()).Replace("\r\n", "\n");
    }

    /// <summary>
    /// Replaces a script's code and returns it as stored. EM_REPLACESEL sends EN_CHANGE, which is
    /// what makes the editor store the text; WM_SETTEXT only changes the box and is lost on the
    /// next selection. The code is stamped with <see cref="AttributionComment"/> as its last line.
    /// </summary>
    public string SetCode(string reference, string code)
    {
        Select(Find(reference).TreeItem);
        var codeBox = GetCodeBox();
        WindowControl.Send(codeBox, EditMessage.SetSelection, 0, -1);
        WindowControl.SendWithText(codeBox, EditMessage.ReplaceSelection, 1, WithAttribution(code).Replace("\n", "\r\n"));
        return GetCode(reference);
    }

    /// <summary>The comment every script written through this server ends with.</summary>
    public const string AttributionComment = "-- Used https://github.com/michaelkocian/war3wemcp";

    /// <summary>The code with <see cref="AttributionComment"/> as its only occurrence, on the last line.</summary>
    private static string WithAttribution(string code)
    {
        var lines = code.Replace("\r\n", "\n").Split('\n').Where(line => line.Trim() != AttributionComment);
        var body = string.Join('\n', lines).TrimEnd();
        return body.Length == 0 ? AttributionComment : body + "\n\n" + AttributionComment;
    }

    /// <summary>The map's name: the tree root, addressing its own custom script code.</summary>
    public string GetMapName() => GetMapItem().Name;

    // ---- categories (folders) ----

    /// <summary>{category key ("Folder", or "Folder/Subfolder" when nested): [script names]} in tree order.</summary>
    public Dictionary<string, List<string>> GetCategories()
    {
        var categories = new Dictionary<string, List<string>>();
        foreach (var item in GetItems())
        {
            if (item.Kind == TriggerItemKind.Category)
            {
                categories[item.Key] = [];
            }
            else if (item.Kind == TriggerItemKind.Script && categories.TryGetValue(ParentKey(item), out var scripts))
            {
                scripts.Add(item.Name);
            }
        }
        return categories;
    }

    private static string ParentKey(TriggerTreeItem item) => item.Key.LastIndexOf('/') is var slash and >= 0 ? item.Key[..slash] : "";

    /// <summary>A category by key, else by name (case-insensitive).</summary>
    private TriggerTreeItem? FindCategory(string reference)
    {
        var categories = GetItems().Where(item => item.Kind == TriggerItemKind.Category).ToList();
        return categories.FirstOrDefault(item => item.Key.EqualsIgnoringCase(reference))
               ?? categories.FirstOrDefault(item => item.Name.EqualsIgnoringCase(reference));
    }

    /// <summary>A new category at the top of the tree, or the existing one of that name. Returns its name.</summary>
    public string CreateCategory(string name)
    {
        var category = FindCategory(name);
        if (category is null)
        {
            category = GetItem(CreateItem(TriggerEditorCommand.NewCategory, GetMapItem().TreeItem, name));
        }
        return category.Name;
    }

    /// <summary>
    /// Deletes a category with all its scripts. Refused if it holds anything else (GUI triggers,
    /// comments), since clearing a category deletes its contents unasked.
    /// </summary>
    public string DeleteCategory(string name)
    {
        var category = FindCategory(name) ?? throw new EditorException($"No category '{name}'.");
        var otherItems = GetItems()
            .Where(item => item.Key.StartsWith(category.Key + "/", StringComparison.Ordinal) && item.Kind != TriggerItemKind.Script)
            .Select(item => item.Name).ToList();
        if (otherItems.Count > 0)
        {
            throw new EditorException($"Category '{category.Name}' holds non-script items: {string.Join(", ", otherItems)}.");
        }
        Clear(category);
        return category.Key;
    }

    /// <summary>
    /// A new custom script at the end of the category (created when missing), so scripts keep the
    /// order they were added in. Returns its key.
    /// </summary>
    public string CreateScript(string name, string categoryName)
    {
        var category = FindCategory(categoryName);
        var categoryTreeItem = category?.TreeItem ?? CreateItem(TriggerEditorCommand.NewCategory, GetMapItem().TreeItem, categoryName);
        var lastChild = GetChildren(GetItem(categoryTreeItem)).LastOrDefault();
        if (lastChild?.Kind == TriggerItemKind.Category)
        {
            // New after a selected folder would put the script inside it: create on top, then move down
            var onTop = GetItem(CreateItem(TriggerEditorCommand.NewCustomScript, categoryTreeItem, name));
            return MoveItem(onTop, "bottom", "", "", "");
        }
        var created = lastChild is null ? null : TryCreateItem(TriggerEditorCommand.NewCustomScript, lastChild.TreeItem, name);
        created ??= CreateItem(TriggerEditorCommand.NewCustomScript, categoryTreeItem, name);   // first in the folder
        return GetItem(created.Value).Key;
    }

    /// <summary>The items directly inside a category (or the map root), in tree order.</summary>
    private List<TriggerTreeItem> GetChildren(TriggerTreeItem category) =>
        category.Kind == TriggerItemKind.Map
            ? GetItems().Where(item => item.Kind != TriggerItemKind.Map && !item.Key.Contains('/')).ToList()
            : GetItems().Where(item => item.Key.StartsWith(category.Key + "/", StringComparison.Ordinal)
                                       && !item.Key[(category.Key.Length + 1)..].Contains('/')).ToList();

    private TriggerTreeItem GetParentCategory(TriggerTreeItem item)
    {
        var slash = item.Key.LastIndexOf('/');
        return slash < 0 ? GetMapItem() : FindCategory(item.Key[..slash]) ?? throw new EditorException($"No folder for '{item.Key}'.");
    }

    /// <summary>A folder by key or name, or the map root by the map's name.</summary>
    private TriggerTreeItem GetFolder(string reference) =>
        reference == GetMapName() ? GetMapItem() : FindCategory(reference) ?? throw new EditorException($"No folder '{reference}'.");

    /// <summary>A script, trigger, comment or folder by key, exact name or name substring.</summary>
    public TriggerTreeItem FindAny(string reference) =>
        Find(reference, TriggerItemKind.Script, TriggerItemKind.Trigger, TriggerItemKind.Comment, TriggerItemKind.Category);

    // ---- moving (Edit > Cut, Edit > Paste) ----

    /// <summary>
    /// Moves a tree item (script, trigger, comment, or folder with its contents) with the editor's
    /// own Cut and Paste, which keep everything (name, code, enabled state, comment). Where to:
    /// right <paramref name="before"/> or <paramref name="after"/> another item, else into
    /// <paramref name="folder"/> (default: its own) at <paramref name="position"/>: "top",
    /// "bottom" or a 0-based index. Scripts, triggers and comments need a folder; folders can go
    /// into another folder or to the top level (folder = the map's name). Returns the new key.
    /// </summary>
    public string MoveItem(TriggerTreeItem item, string position, string folder, string before, string after)
    {
        TriggerTreeItem parent;
        int index;
        if (after.Length > 0 || before.Length > 0)
        {
            var target = FindAny(after.Length > 0 ? after : before);
            if (target.TreeItem == item.TreeItem)
            {
                return item.Key;
            }
            parent = GetParentCategory(target);
            var siblings = GetChildren(parent).Where(child => child.TreeItem != item.TreeItem).ToList();
            index = siblings.FindIndex(child => child.TreeItem == target.TreeItem) + (after.Length > 0 ? 1 : 0);
        }
        else
        {
            parent = folder.Length == 0 ? GetParentCategory(item) : GetFolder(folder);
            var count = GetChildren(parent).Count(child => child.TreeItem != item.TreeItem);
            var trimmed = position.Trim().ToLowerInvariant();
            index = trimmed switch
            {
                "top" or "first" => 0,
                "bottom" or "last" or "" => count,
                _ when int.TryParse(trimmed, out var number) && number >= 0 => Math.Min(number, count),
                _ => throw new EditorException($"Unknown position '{position}'; use top, bottom or a 0-based index, or give before/after."),
            };
        }
        if (parent.Kind == TriggerItemKind.Map && item.Kind != TriggerItemKind.Category)
        {
            throw new EditorException($"'{item.Name}' must be inside a folder; only folders can be at the top level.");
        }
        if (item.Kind == TriggerItemKind.Category && (parent.Key == item.Key || parent.Key.StartsWith(item.Key + "/", StringComparison.Ordinal)))
        {
            throw new EditorException($"Folder '{item.Key}' cannot be moved into itself.");
        }
        return Place(item, parent, index).Key;
    }

    /// <summary>
    /// Puts a folder's items in the given order (names or keys); items not listed keep their
    /// relative order after the listed ones. Only items out of place are moved. Returns the
    /// folder's items in their new order.
    /// </summary>
    public List<string> ReorderFolder(string folder, IReadOnlyList<string> order)
    {
        var parent = GetFolder(folder);
        var children = GetChildren(parent);
        var listed = order.Select(reference =>
            children.FirstOrDefault(child => child.Key == reference || child.Name == reference)
            ?? children.FirstOrDefault(child => child.Name.EqualsIgnoringCase(reference))
            ?? throw new EditorException($"'{reference}' is not directly inside '{parent.Key}' (it holds: {string.Join(", ", children.Select(child => child.Name))}).")).ToList();
        if (listed.DistinctBy(child => child.TreeItem).Count() != listed.Count)
        {
            throw new EditorException("An item is listed twice.");
        }
        var names = listed.Concat(children.Where(child => !listed.Contains(child))).Select(child => child.Name).ToList();
        for (var index = 0; index < names.Count; index++)
        {
            var current = GetChildren(parent);
            if (current[index].Name != names[index])
            {
                Place(current.First(child => child.Name == names[index]), parent, index);
                parent = GetFolder(parent.Kind == TriggerItemKind.Map ? GetMapName() : parent.Key);
            }
        }
        return GetChildren(parent).Select(child => child.Name).ToList();
    }

    /// <summary>
    /// Copies a script (Edit > Copy, Paste: code, enabled state and comment) right after the
    /// original, or to the bottom of <paramref name="folder"/>, named <paramref name="newName"/>
    /// (default: the editor's "Name Copy"). Returns the copy's key.
    /// </summary>
    public string CopyScript(string reference, string newName, string folder)
    {
        var script = Find(reference, TriggerItemKind.Script, TriggerItemKind.Trigger);
        if (newName.Length > 0 && GetItems().Any(item => item.Name == newName && item.Kind is TriggerItemKind.Script or TriggerItemKind.Trigger))
        {
            throw new EditorException($"A script named '{newName}' already exists.");
        }
        Select(script.TreeItem);
        RunCommand(TriggerEditorCommand.Copy);
        var copy = Paste(script, script.Name + " Copy");
        if (folder.Length > 0)
        {
            var movedKey = MoveItem(copy, "bottom", folder, "", "");
            copy = GetItems().First(item => item.Key == movedKey);
        }
        return newName.Length > 0 ? Rename(copy.Key, newName) : copy.Key;
    }

    /// <summary>
    /// Puts an item at <paramref name="index"/> among <paramref name="parent"/>'s other items.
    /// Paste lands right after a selected script but inside a selected folder, so to follow a
    /// folder the item is pasted on top and the items that belong above it are lifted back over it.
    /// </summary>
    private TriggerTreeItem Place(TriggerTreeItem item, TriggerTreeItem parent, int index)
    {
        var siblings = GetChildren(parent).Where(child => child.TreeItem != item.TreeItem).ToList();
        index = Math.Clamp(index, 0, siblings.Count);
        if (GetChildren(parent).FindIndex(child => child.TreeItem == item.TreeItem) == index)
        {
            return item;                                         // already there
        }
        var previous = index > 0 ? siblings[index - 1] : null;
        if (previous is not null && previous.Kind != TriggerItemKind.Category)
        {
            return CutAndPaste(item, previous.Key);
        }
        var parentKey = parent.Key;
        var moved = CutAndPaste(item, parentKey);
        foreach (var sibling in siblings.Take(index).Reverse())
        {
            CutAndPaste(GetItems().First(entry => entry.TreeItem == sibling.TreeItem), parentKey);
        }
        return GetItems().FirstOrDefault(entry => entry.Key == moved.Key) ?? moved;
    }

    /// <summary>
    /// Cuts an item and pastes it right after the item <paramref name="anchorKey"/> (first inside
    /// it when it is a folder or the map root); returns the item at its new place.
    /// </summary>
    /// <remarks>
    /// Cut only marks the item, as Explorer does: it stays in the tree until Paste, which moves it
    /// (a new tree item; the old one goes). So a failed paste leaves the tree unchanged.
    /// </remarks>
    private TriggerTreeItem CutAndPaste(TriggerTreeItem item, string anchorKey)
    {
        Select(item.TreeItem);
        RunCommand(TriggerEditorCommand.Cut);
        var anchor = GetItems().FirstOrDefault(current => current.Key == anchorKey)
                     ?? throw new EditorException($"The destination '{anchorKey}' is gone; nothing was moved.");
        return Paste(anchor, item.Name, item.TreeItem);
    }

    /// <summary>
    /// Pastes the editor's clipboard item at <paramref name="anchor"/>; returns the new item, named
    /// <paramref name="name"/>. For a cut item (<paramref name="cutTreeItem"/>), the paste also
    /// removes the original.
    /// </summary>
    private TriggerTreeItem Paste(TriggerTreeItem anchor, string name, long cutTreeItem = 0)
    {
        var existing = GetItems().Select(item => item.TreeItem).ToHashSet();
        TriggerTreeItem? pasted = null;
        for (var attempt = 0; attempt < 2 && pasted is null; attempt++)
        {
            Select(anchor.TreeItem);
            RunCommand(TriggerEditorCommand.Paste);
            Poll.Until(() =>
            {
                items = null;
                var current = GetItems();
                pasted = current.FirstOrDefault(item => !existing.Contains(item.TreeItem) && item.Name == name);
                return pasted is not null && (cutTreeItem == 0 || current.All(item => item.TreeItem != cutTreeItem));
            }, TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(50));
        }
        return pasted ?? throw new EditorException($"Pasting '{name}' at '{anchor.Key}' failed; nothing was moved.");
    }

    /// <summary>
    /// Applies exact text replacements to a script's code, in order: each old text must occur
    /// exactly once (else nothing is written). Returns the code as stored.
    /// </summary>
    public string EditCode(string reference, IReadOnlyList<(string Old, string New)> edits)
    {
        var code = GetCode(reference);
        foreach (var (old, replacement) in edits)
        {
            var normalized = old.Replace("\r\n", "\n");
            var first = code.IndexOf(normalized, StringComparison.Ordinal);
            if (normalized.Length == 0 || first < 0)
            {
                throw new EditorException($"Text not found in '{reference}': {Preview(normalized)}");
            }
            if (code.IndexOf(normalized, first + 1, StringComparison.Ordinal) >= 0)
            {
                throw new EditorException($"Text occurs more than once in '{reference}' (add context to make it unique): {Preview(normalized)}");
            }
            code = string.Concat(code.AsSpan(0, first), replacement.Replace("\r\n", "\n"), code.AsSpan(first + normalized.Length));
        }
        return SetCode(reference, code);
    }

    private static string Preview(string text) => text.Length > 80 ? text[..80] + "..." : text;

    // ---- enabled state and validation ----

    private MenuCommand GetMenuCommand(int id) =>
        WindowMenu.GetCommands(GetWindow()).FirstOrDefault(command => command.Id == id)
        ?? throw new EditorException($"The Trigger Editor has no menu command {id}.");

    /// <summary>Whether a script (or the item named) is enabled: the Edit > Enable Trigger check for the selected item.</summary>
    public bool IsEnabled(string reference)
    {
        Select(Find(reference, TriggerItemKind.Script, TriggerItemKind.Trigger).TreeItem);
        return WindowMenu.GetState(GetWindow(), GetMenuCommand(TriggerEditorCommand.EnableTrigger)).Checked;
    }

    /// <summary>Enables or disables a script; a disabled script is left out of the compiled map script. Returns the new state.</summary>
    public bool SetEnabled(string reference, bool enabled)
    {
        if (IsEnabled(reference) != enabled)
        {
            RunCommand(TriggerEditorCommand.EnableTrigger);
            if (!Poll.Until(() => IsEnabled(reference) == enabled, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(50)))
            {
                throw new EditorException($"Could not {(enabled ? "enable" : "disable")} '{reference}'.");
            }
        }
        return enabled;
    }

    /// <summary>
    /// File > Validate Map Triggers: the editor checks the map's triggers and answers with a
    /// message box, which is read and closed. Returns its title and text.
    /// </summary>
    public List<DialogInfo> ValidateTriggers()
    {
        var before = DialogText.Snapshot(connection);
        WindowControl.PostCommand(GetWindow(), TriggerEditorCommand.ValidateTriggers);
        var dialogs = DialogText.WaitForNew(connection, before, TimeSpan.FromSeconds(3));   // a clean map shows nothing
        var results = dialogs.Select(DialogText.Describe).ToList();
        foreach (var dialog in dialogs)
        {
            DialogText.Answer(dialog, "OK");
        }
        return results;
    }

    /// <summary>Renames a script (or a category). Returns the new key.</summary>
    public string Rename(string reference, string newName, bool isCategory = false)
    {
        var treeItem = isCategory
            ? (FindCategory(reference) ?? throw new EditorException($"No category '{reference}'.")).TreeItem
            : Find(reference, TriggerItemKind.Script, TriggerItemKind.Trigger, TriggerItemKind.Comment).TreeItem;
        var tree = Select(treeItem);
        FocusTree();
        var labelEdit = tree.BeginLabelEdit(treeItem);
        if (labelEdit == IntPtr.Zero)
        {
            throw new EditorException($"'{reference}' cannot be renamed.");
        }
        CommitLabel(labelEdit, newName);
        items = null;
        return GetItem(treeItem).Key;
    }

    /// <summary>Deletes a script item (Edit > Clear; the editor does not confirm). Returns its key.</summary>
    public string DeleteScript(string reference)
    {
        var script = Find(reference, TriggerItemKind.Script);
        Clear(script);
        return script.Key;
    }

    /// <summary>Deletes a tree item with Edit > Clear and waits until it is gone from the tree.</summary>
    private void Clear(TriggerTreeItem item)
    {
        Select(item.TreeItem);
        RunCommand(TriggerEditorCommand.Clear);
        var gone = Poll.Until(() =>
        {
            items = null;
            return GetItems().All(current => current.TreeItem != item.TreeItem);
        }, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(50));
        if (!gone)
        {
            throw new EditorException($"Could not delete '{item.Key}'.");
        }
    }
}
