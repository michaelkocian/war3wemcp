namespace War3weMcp.Features.TriggerEditor;

/// <summary>Menu command ids of the Trigger Editor (WM_COMMAND).</summary>
internal static class TriggerEditorCommand
{
    /// <summary>Main window: Module > Trigger Editor.</summary>
    public const int Open = 1793;
    /// <summary>New > Category; acts on the tree only while it has keyboard focus, and starts a label edit.</summary>
    public const int NewCategory = 512;
    /// <summary>New > Custom Script; same as <see cref="NewCategory"/>.</summary>
    public const int NewCustomScript = 515;
    /// <summary>Edit > Cut: removes the selected item (a category with its contents) onto the editor's own clipboard.</summary>
    public const int Cut = 259;
    /// <summary>Edit > Copy: copies the selected item onto the editor's own clipboard (not the Windows clipboard).</summary>
    public const int Copy = 260;
    /// <summary>
    /// Edit > Paste: inserts the clipboard item right after the selected item, or first inside a
    /// selected category (or the map root). A copy whose name is taken gets " Copy" appended.
    /// </summary>
    public const int Paste = 263;
    /// <summary>Edit > Clear: deletes the selected item (a category with all its contents) without confirming.</summary>
    public const int Clear = 264;
    /// <summary>Edit > Enable Trigger: toggles the selected item; its menu check shows the state.</summary>
    public const int EnableTrigger = 272;
    /// <summary>File > Validate Map Triggers (Ctrl+F10): answers with a message box.</summary>
    public const int ValidateTriggers = 15;
}

/// <summary>Control ids of the Trigger Editor window.</summary>
internal static class TriggerEditorControl
{
    public const string WindowTitle = "Trigger Editor";
    public const int Tree = 11;
    public const int CodeBox = 17;
    // Panel controls whose visibility tells item kinds apart.
    public const int Comment = 12;
    public const int Functions = 13;
    public const int InitiallyOn = 15;
    public const int VariableName = 21;
}
