using War3weMcp.Exceptions;
using War3weMcp.Shared.Timing;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>A newly created custom object: its key, raw id, the shown value of each field set (warnings included), and the fields that could not be set.</summary>
internal sealed record CreatedObject(string Key, string ObjectId, Dictionary<string, string> Fields, Dictionary<string, string> FieldErrors);

internal sealed partial class ObjectEditorDriver
{
    private static readonly TimeSpan IdPromptTimeout = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Creates a custom object as a copy of the base object (whole-object Copy/Paste) and sets
    /// <paramref name="fields"/> on it. The editor always prompts for the new object's id while
    /// pasting, pre-filled with the next free id; that offer is read and confirmed. An explicit
    /// id is checked first, because the editor silently accepts duplicate ids (the objects then
    /// share data).
    /// </summary>
    public CreatedObject CreateObject(long baseTreeItem, IReadOnlyDictionary<string, string> fields, string? newId)
    {
        if (!string.IsNullOrEmpty(newId)
            && GetObjects().Where(editorObject => editorObject.IsCustom).Any(editorObject => TryGetObjectId(editorObject.TreeItem) == newId))
        {
            throw new EditorException($"Id '{newId}' is already used by a custom object.");
        }
        var baseName = GetObject(ResolveMoved(baseTreeItem))?.Name
                       ?? throw new EditorException("The base object is no longer in the tree; run refresh and retry.");
        CloseStrayDialogs();
        var tree = GetTree();
        SelectObject(baseTreeItem);
        RunPaneCommand(tree.Handle, ObjectEditorCommand.Copy);
        var windowsBefore = SnapshotTopLevelWindows();
        RunPaneCommand(tree.Handle, ObjectEditorCommand.Paste, post: true);
        newId = ConfirmIdPrompt(windowsBefore, newId);

        // Adding an object rebuilds the Custom subtree under new handles, so the new object is
        // found by its id among the custom objects carrying the base's name (a custom label is
        // "name suffix", so a fresh copy reads "name "), normally just the new one.
        ForgetObjects();
        var sameName = GetObjects().Where(editorObject => editorObject.IsCustom && editorObject.Name.StartsWith(baseName, StringComparison.Ordinal)).ToList();
        var created = sameName.FirstOrDefault(editorObject =>
                          (sameName.Count == 1 && newId.Length == 0) || TryGetObjectId(editorObject.TreeItem) == newId)
                      ?? throw new EditorException($"Paste did not create an object with id '{newId}'.");
        if (newId.Length == 0)
        {
            newId = GetObjectId(created.TreeItem);
        }

        var fieldResults = new Dictionary<string, string>();
        var fieldErrors = new Dictionary<string, string>();
        foreach (var (field, value) in fields)
        {
            try
            {
                fieldResults[field] = SetField(created.TreeItem, field, value);
            }
            catch (EditorException exception) when (exception is not EditorConnectionLostException)
            {
                fieldErrors[field] = exception.Message;          // keep going: the object exists already
            }
        }
        if (fields.Count > 0)                                    // a renamed object gets a new tree label
        {
            ForgetObjects();
            created = GetObject(ResolveMoved(created.TreeItem))
                      ?? throw new EditorException($"Created object '{newId}', but lost track of it in the tree; run refresh.");
        }
        return new CreatedObject(created.Key, newId, fieldResults, fieldErrors);
    }

    /// <summary>Waits for the "Object ID" prompt, fills in or reads the id, and confirms it. Returns the id.</summary>
    private string ConfirmIdPrompt(HashSet<IntPtr> windowsBefore, string? newId)
    {
        var prompt = Poll.Until(() => connection.GetTopLevelWindows()
                .FirstOrDefault(window => !windowsBefore.Contains(window.Handle)
                                          && window.Title.StartsWith(ObjectEditorControl.ObjectIdPromptTitlePrefix, StringComparison.Ordinal)).Handle,
            IdPromptTimeout, TimeSpan.FromMilliseconds(20));
        if (prompt == IntPtr.Zero)
        {
            throw new EditorException("The editor did not prompt for the new object's id.");
        }
        var idBox = WindowInspector.GetChildren(prompt).FirstOrDefault(child => WindowInspector.GetClassName(child) == "Edit");
        if (idBox == IntPtr.Zero)
        {
            WindowControl.PostClose(prompt);
            throw new EditorException("The editor's object id prompt has no id box.");
        }
        if (!string.IsNullOrEmpty(newId))
        {
            WindowControl.SetText(idBox, newId);
        }
        else
        {
            newId = WindowControl.GetText(idBox).Trim();         // the editor's offer: the next free id
        }
        var okButton = WindowInspector.FindChildByControlId(prompt, ObjectEditorControl.OkButton);
        if (okButton == IntPtr.Zero)
        {
            WindowControl.PostClose(prompt);
            throw new EditorException("The editor's object id prompt has no OK button.");
        }
        WindowControl.PostClick(okButton);
        if (!Poll.Until(() => !WindowInspector.Exists(prompt), IdPromptTimeout, TimeSpan.FromMilliseconds(20)))
        {
            WindowControl.PostClose(prompt);
            throw new EditorException($"The editor did not accept id '{newId}'.");
        }
        return newId;
    }
}
