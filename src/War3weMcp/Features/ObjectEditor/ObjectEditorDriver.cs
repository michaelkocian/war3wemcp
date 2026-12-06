using War3weMcp.Exceptions;
using War3weMcp.Shared.Controls;
using War3weMcp.Shared.Editor;
using War3weMcp.Shared.Interop;
using War3weMcp.Shared.Memory;
using War3weMcp.Shared.Timing;
using War3weMcp.Shared.Windows;

namespace War3weMcp.Features.ObjectEditor;

/// <summary>
/// Drives the World Editor's Object Editor through its standard Windows controls: no injection,
/// no file I/O except the per-version cache of learned option lists. One instance per editor
/// connection; its caches (object trees, field rows, clipboard address) persist across tool calls.
/// </summary>
internal sealed partial class ObjectEditorDriver
{
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan OpenPollInterval = TimeSpan.FromMilliseconds(500);

    private readonly WorldEditorConnection connection;
    private readonly RemoteProcess process;
    private IntPtr objectEditorWindow;
    private IntPtr tabControl;

    public ObjectEditorDriver(WorldEditorConnection connection)
    {
        this.connection = connection;
        process = connection.Process;
    }

    // ---- the Object Editor window ----

    /// <summary>
    /// The Object Editor window, opened if needed. A minimized one is restored without
    /// activating it: Copy/Paste need keyboard focus in its panes, which a minimized window
    /// cannot take. A new window (closed and reopened, or another map loaded) drops every cache
    /// tied to the old one.
    /// </summary>
    public IntPtr GetWindow()
    {
        if (!WindowInspector.Exists(objectEditorWindow))
        {
            var window = FindOrOpenWindow();
            if (objectEditorWindow != IntPtr.Zero)
            {
                ForgetWindowCaches();
            }
            objectEditorWindow = window;
        }
        if (WindowInspector.IsMinimized(objectEditorWindow))
        {
            WindowControl.RestoreWithoutActivating(objectEditorWindow);
        }
        return objectEditorWindow;
    }

    private IntPtr FindOrOpenWindow()
    {
        var window = connection.FindTopLevelWindow(ObjectEditorControl.WindowTitle);
        if (window != IntPtr.Zero)
        {
            return window;
        }
        if (HasHiddenObjectEditor())                             // hidden with a minimized main window: restore that first
        {
            WindowControl.RestoreWithoutActivating(connection.MainWindow);
            window = Poll.Until(() => connection.FindTopLevelWindow(ObjectEditorControl.WindowTitle), TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(50));
            if (window != IntPtr.Zero)
            {
                return window;
            }
        }
        if (WindowInspector.IsMinimized(connection.MainWindow))
        {
            throw new EditorNotReadyException("The World Editor is minimized, which hides its Object Editor; "
                                              + "restore it (it may stay in the background).");
        }
        // Also shows an Object Editor that stayed hidden after the main window was restored.
        WindowControl.PostCommand(connection.MainWindow, ObjectEditorCommand.Open);
        window = Poll.Until(() => connection.FindTopLevelWindow(ObjectEditorControl.WindowTitle), OpenTimeout, OpenPollInterval);
        return window != IntPtr.Zero ? window : throw new MapNotLoadedException("Object Editor");
    }

    private bool HasHiddenObjectEditor()
    {
        var hidden = NativeMethods.FindWindowW(null, ObjectEditorControl.WindowTitle);
        return hidden != IntPtr.Zero && WindowInspector.GetProcessId(hidden) == connection.ProcessId;
    }

    private void ForgetWindowCaches()
    {
        tabControl = IntPtr.Zero;
        clipboardAddress = 0;
        objectsByTab.Clear();
        fieldRowsByLayout.Clear();
        movedTreeItems.Clear();
    }

    // ---- object type tabs ----

    private IntPtr GetTabControl()
    {
        if (!WindowInspector.Exists(tabControl))
        {
            tabControl = WindowInspector.GetChildren(GetWindow())
                .FirstOrDefault(child => WindowInspector.GetClassName(child) == ObjectEditorControl.TabControlClass);
            if (tabControl == IntPtr.Zero)
            {
                throw new EditorException("The Object Editor has no object type tabs; is it fully open?");
            }
        }
        return tabControl;
    }

    private int CurrentTab => (int)WindowControl.Send(GetTabControl(), TabControlMessage.GetCurrentSelection);

    private string CurrentObjectType => ObjectType.TabNames[CurrentTab];

    /// <summary>
    /// Switches to an object type tab: units, items, destructibles, doodads, abilities, buffs,
    /// upgrades. Each tab has its own tree and field list.
    /// </summary>
    public int UseObjectType(string objectType)
    {
        var wantedTab = ObjectType.ToTabIndex(objectType);
        if (CurrentTab != wantedTab)
        {
            WindowControl.Send(GetTabControl(), TabControlMessage.SetCurrentFocus, wantedTab);   // selects and notifies
        }
        return wantedTab;
    }

    /// <summary>The current tab's object tree.</summary>
    private RemoteTreeView GetTree() =>
        new(process, NativeMethods.GetDlgItem(GetWindow(), ObjectEditorControl.TreeIdBase + ObjectEditorControl.IdStepPerTab * CurrentTab));

    /// <summary>The current tab's field list.</summary>
    private RemoteListView GetFieldList() =>
        new(process, NativeMethods.GetDlgItem(GetWindow(), ObjectEditorControl.FieldListIdBase + ObjectEditorControl.IdStepPerTab * CurrentTab));

    // ---- commands ----

    /// <summary>
    /// Runs Copy/Paste/Modify/Reset on a pane. They act on whichever pane has keyboard focus (the
    /// field list: a field value, the tree: whole objects), so it is focused first.
    /// <paramref name="post"/> for commands that open a modal dialog, which SendMessage would wait in.
    /// </summary>
    private void RunPaneCommand(IntPtr pane, int command, bool post = false)
    {
        var window = GetWindow();
        if (!WindowControl.Focus(pane))
        {
            throw new EditorException("Could not give keyboard focus to the Object Editor (is the World Editor minimized?); "
                                      + "the command would silently do nothing.");
        }
        if (post)
        {
            WindowControl.PostCommand(window, command);
        }
        else
        {
            WindowControl.SendCommand(window, command);
        }
    }

    /// <summary>
    /// Closes leftover dialogs (e.g. a Find window) that would swallow commands: dialogs owned by
    /// a module window. Modules themselves are unowned and palettes are owned by the main window;
    /// those stay open.
    /// </summary>
    private void CloseStrayDialogs()
    {
        int[] dismissingButtons = [ObjectEditorControl.CancelButton, 2, ObjectEditorControl.OkButton];
        foreach (var window in connection.GetTopLevelWindows())
        {
            var owner = WindowInspector.GetOwner(window.Handle);
            if (window.ClassName != DialogClass.Name || owner == IntPtr.Zero || owner == connection.MainWindow)
            {
                continue;
            }
            var button = WindowInspector.GetChildren(window.Handle).FirstOrDefault(child =>
                WindowInspector.GetClassName(child) == "Button" && dismissingButtons.Contains(WindowInspector.GetControlId(child)));
            if (button != IntPtr.Zero)
            {
                WindowControl.PostClick(button);
            }
            WindowControl.PostClose(window.Handle);
            Thread.Sleep(200);
        }
    }

    /// <summary>The handles of the editor's visible top-level windows, to spot a dialog that appears next.</summary>
    private HashSet<IntPtr> SnapshotTopLevelWindows() =>
        connection.GetTopLevelWindows().Select(window => window.Handle).ToHashSet();
}
