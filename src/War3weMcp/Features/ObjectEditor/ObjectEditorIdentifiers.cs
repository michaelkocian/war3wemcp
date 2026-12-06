namespace War3weMcp.Features.ObjectEditor;

/// <summary>Menu command ids of the World Editor's Object Editor (WM_COMMAND).</summary>
internal static class ObjectEditorCommand
{
    /// <summary>Main window: Module > Object Editor.</summary>
    public const int Open = 1795;
    /// <summary>Edit > Copy; acts on whichever pane has keyboard focus (field list: a value, tree: a whole object).</summary>
    public const int Copy = 256;
    /// <summary>Edit > Paste; on the tree it creates an object and prompts for its id.</summary>
    public const int Paste = 257;
    /// <summary>Edit > Modify Field: opens the selected field's value dialog.</summary>
    public const int ModifyField = 264;
    /// <summary>Edit > Reset Selected Field To Default (Ctrl+R).</summary>
    public const int ResetField = 265;
    /// <summary>File > Delete Custom &lt;type&gt;; the editor does not confirm.</summary>
    public const int DeleteCustomObject = 10;
    /// <summary>File > Reset Selected &lt;type&gt; To Defaults.</summary>
    public const int ResetObject = 12;
}

/// <summary>Control ids and window titles of the Object Editor and its dialogs.</summary>
internal static class ObjectEditorControl
{
    public const string WindowTitle = "Object Editor";
    public const string TabControlClass = "SysTabControl32";
    /// <summary>Each tab has its own tree (12, 112, 212, ...) and field list (13, 113, 213, ...).</summary>
    public const int TreeIdBase = 12;
    public const int FieldListIdBase = 13;
    public const int IdStepPerTab = 100;
    /// <summary>The value dialogs' OK and Cancel buttons.</summary>
    public const int OkButton = 10;
    public const int CancelButton = 11;
    /// <summary>The new object's id prompt, shown while pasting an object.</summary>
    public const string ObjectIdPromptTitlePrefix = "Object ID";
}
